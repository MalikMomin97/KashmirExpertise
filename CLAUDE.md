# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

BizAccounts is an offline, single-user Windows desktop accounting app, shown to users as **KashmirExpertise** (owner Faizan; `Domain/AppInfo.cs`). Code, namespaces, `AssemblyName` and the `BIZACCOUNTS_HOME` variable keep the BizAccounts name (the font pack URI depends on `BizAccounts.App;component`). It is (.NET 10, WPF, EF Core + SQLite), built from an SRS. `FR-xxx`, `NFR-xxx`, `A-xx` and `SRS n` references in comments point to that document, which is not in the repo. README.md has the feature coverage table and the open questions.

## Commands

Run from the repo root.

```powershell
dotnet build
dotnet test
dotnet test --filter "FullyQualifiedName~Contra_same_account_is_rejected"   # single test

# Run the app against a scratch folder, not the real books in %LOCALAPPDATA%\KashmirExpertise
$env:BIZACCOUNTS_HOME = "C:\some\scratch\folder"; dotnet run --project src/BizAccounts.App

dotnet publish src/BizAccounts.App -c Release -r win-x64 --self-contained -o publish

# Migrations (after changing entities or AppDbContext)
dotnet tool restore
dotnet ef migrations add <Name> --project src/BizAccounts.Data
dotnet ef migrations has-pending-model-changes --project src/BizAccounts.Data
```

- The app applies migrations at startup and after a restore, so existing user databases and old backups must upgrade cleanly.
- Only one app instance can run at a time (named mutex), even with a different `BIZACCOUNTS_HOME`.
- Error logs always go to `%LOCALAPPDATA%\KashmirExpertise\Logs`, ignoring `BIZACCOUNTS_HOME`.
- The data folder was `%LOCALAPPDATA%\BizAccounts` before the rename. `Db.DefaultDataFolder` uses the old folder until `Db.MoveLegacyFolder()` renames it, which only the normal UI start does, after taking the single-instance mutex (keep the mutex name `Local\BizAccounts.SingleInstance` so old and new versions exclude each other).
- `KashmirExpertise.exe --daily-backup` runs headless (no window, no mutex) and makes today's `daily_*` backup. The app registers a per-user Windows scheduled task "KashmirExpertise Daily Backup" for 6:00 with StartWhenAvailable (`BackupScheduler`), re-registers it on each start so it follows the exe, and catches up at start if today's backup is missing. Both are skipped when `BIZACCOUNTS_HOME` is set, so dev and test runs never touch the task.
- Releases: `.\release.ps1 -Version x.y.z` builds both exes and packs them with Velopack into `releases\` (git-ignored); add `-Publish -Notes file.md` to upload to GitHub Releases of `MalikMomin97/KashmirExpertise` (uses `gh auth token --user MalikMomin97`). It renames `BizAccounts.App.exe` to `KashmirExpertise.exe` and ships `Connect-OpenCode.cmd`, the OpenCode guide and the manual PDF inside the package. The pack id must stay `KashmirExpertise.App`: Velopack installs to `%LOCALAPPDATA%\<pack id>` and deletes it on uninstall, so it must differ from the books folder.
- Auto-update (`Infrastructure/AppUpdater.cs`, Velopack): `Program.Main` runs `VelopackApp` before WPF starts (install/update/uninstall hooks), and applies a downloaded update at the next start, except from `--daily-backup`, when another copy is open, or while OpenCode runs `KashmirExpertise.Mcp.exe` from the install folder. The installed app checks GitHub 5 s after opening and every 6 h, downloads in the background, takes a `preupdate_` backup and shows the "Restart to update" banner. Only installed copies update; loose exes and dev builds don't. `KE_UPDATE_FEED` points the updater at a local folder or URL for testing (it then also works with `BIZACCOUNTS_HOME`); to test, build to a scratch folder with `-PackId KashmirExpertise.UpdateTest -SkipTests` and install that Setup.exe. Uninstall removes the morning task only if it points into the install folder (`BackupScheduler.UnregisterIfInside`).

## Architecture

Dependencies go App → Services → Data → Domain. Business rules live in Services; view models only build input and show results.

`src/BizAccounts.Mcp` (exe `KashmirExpertise.Mcp.exe`) is a stdio MCP server (ModelContextProtocol SDK) that lets AI agents such as Claude Code and OpenCode run the whole app: entries, edit, void, delete, daily closing, reports, setup and backups. It is a second front end over the same Services, like the view models. Rules:
- Tools build a `TxnDraft` and go through `Books.Submit`, which returns `saved`, `needs_confirmation` (warnings; the agent re-calls with `confirm_warnings=true`) or `rejected`. Never write to the database directly.
- Tools take rupees as decimals, names instead of ids (`Books.Pick` does exact, then unique partial matching), and text dates. They return JSON via `Books.Run`, which turns `ToolError`/`BusinessRuleException` into a readable answer.
- `AuditSource.Tag = "AI agent"` marks its changes in the audit log. Restore and delete-all refuse while the app holds the single-instance mutex.
- When a `TxnType` or form field is added, add or extend the matching tool and `Books.ToDraft` (used by `edit_entry`), and cover it in `McpToolTests`.
- The app notices outside changes with `ChangeWatcher` (polls the db and -wal file stamps, holds no handle) and calls `MainViewModel.OnBooksChangedElsewhere`.
- User setup and example prompts: `docs/AI-Agents.md`. Publish it like the app and ship it next to `KashmirExpertise.exe`.

### Ledger model

- Everything is a `Txn` header (`Amount` always ≥ 0) plus `TxnLine`s with signed amounts per money account (+ in, − out). This is not double-entry: lines only cover money accounts.
- **Balances are never stored.** `BalanceService` derives account, supplier, customer and loan balances from opening balances plus transactions. Any new query over transactions must filter `Status == TxnStatus.Posted`, or voided entries will count.
- Some types have no lines (`CreditPurchase`, `SupplierCreditNote`, goods drawings, memos). On sales, the unpaid credit portion is also not a line: it is `Amount` minus the sum of the lines.
- Customers and loan parties have no table. They are matched by the free-text `Txn.Party`, trimmed and case-insensitive. Suppliers do have a master table.
- A `PaymentMethod` maps to a `MoneyAccount`; a null account means credit.
- Money is `long` paise everywhere; use the `Money` helper to parse and format, never floating point. Item quantities are ×1000 (`QuantityMilli`).
- `AccountingPeriod` (`"yyyy-MM"`) is optional and separate from `Date`. Reports run on a period basis fall back to the transaction month when it is null.

### Posting

- All transactions are created through `PostingService.Post(TxnDraft, confirmWarnings)`, including the daily closing's cash adjustment. It normalizes the draft, builds lines, validates, assigns a number (`SAL-000001`) and writes the audit entry in one DB transaction.
- `OpResult` carries errors (never saved) and warnings (not saved until called again with `confirmWarnings: true`). In the UI, `ViewModelBase.PostWithConfirm` handles that round trip.
- `PostingService.Update(id, draft)` rewrites a transaction in place, keeping its id and number (renumbered only if the prefix changes). Inside its DB transaction it marks the old version voided first, so the normal validation (balances, duplicates, overpayment, returns) ignores it, and it rolls back unless saved. `Delete` erases a transaction with its lines, items and audit rows; `Void` keeps it marked voided. `EditDetails` changes only descriptive fields. Closed days block posting, editing, deleting and voiding; a sale with linked returns can't be edited, voided or deleted.
- In the UI, `TxnActions.EditHandler` (set by `MainViewModel`) opens an entry in its own form via `EntryFormBase.BeginEdit`. Each form implements `LoadForEdit`, and while `IsEditing` is true, Save calls `Update`. A new entry form needs a `LoadForEdit` and a case in that handler, plus `<ContentControl Style="{StaticResource EditBanner}"/>` in its Save bar.
- Master data and backup operations signal rule failures by throwing `BusinessRuleException`, which `ViewModelBase.Try` turns into a message.

To add a `TxnType`, update `TxnTypeInfo` (prefix, label, inflow/outflow/transfer), `PostingService.ValidateByType`, and the classification in `DashboardService.GetTotals`, which also feeds the Income & Expense report. Check `BalanceService` if it affects supplier, customer or loan balances.

Savings, contra and drawings must stay out of operating expenses, and paying a supplier must not count as a second expense. Money can be spent straight from a savings account through its payment method (`DbInitializer.EnsureSavingsMethods` adds a "Savings" method once per database, flagged by the `SavingsMethodsAdded` setting). Such spending counts once, when spent; `PeriodTotals.SpentFromSavings` tracks it and `WorkbookPaidFromSavings` keeps it out of `WorkbookTotalOutflow`, since the workbook already counted the saving. `ReportKind.SavingsStatement` lists saved, spent and withdrawn with a running balance. `PeriodTotals` keeps `BusinessResult` separate from `WorkbookProfit`, which reproduces the user's old spreadsheet for comparison only.

### Conventions

- Services are singletons that open a short-lived context per operation with `db.Create()`. Static `internal` helpers taking an `AppDbContext` exist so rules can share the caller's context and transaction.
- Take the date and time from `IClock` in services, not `DateTime.Now`.
- The EF Core packages float on `10.*`; when a new patch appears, run `dotnet restore --force` or the test project fails with CS1705.
- Enums are stored as strings, so renaming a member breaks existing data.
- The database uses WAL. Copy it through `BackupService`, not with a plain file copy. `BackupService.EraseAllData` (Settings, Delete all data) takes a `predelete_` backup, deletes the file and re-seeds it as on first run; after it or a restore, `SettingsViewModel.DataReplaced` makes `MainViewModel` cancel open edits and refresh.

### UI

- Page view models are singletons that live for the whole session. `OnActivated()` runs on each navigation and must reload lookups.
- A new page needs: registration in `App.BuildServices`, a `NavItem` in `MainViewModel`, a `DataTemplate` in `MainWindow.xaml`, and a class in `Views/CodeBehind.cs` (all views' code-behind is in that one file).
- Light mode only, Warm Beige & Terracotta. Every colour lives in `Themes/Palette.xaml` (merged first in `App.xaml`); styles and control templates are in `Themes/Modern.xaml`. Use colours through `DynamicResource`, never a hex value in a view. Text tones such as `AccentText`, `Muted`, `Good` and `Bad` are a shade deeper than their fills to keep 4.5:1 contrast, so use them for text and `Accent` or the `*Fill` keys for fills. Chart colours `Series1`–`Series5` were checked for colour-blind separation, so keep their order. Reuse keys such as `Card`, `H2`, `Label`, `Primary`, `DangerSolid`, `AmountBox`, `RightCell` with `RightHeader`.
- The UI font is Inter, embedded from `Assets/Fonts` under the SIL Open Font License (`Inter-OFL.txt` must ship with it). Icons are Segoe Fluent Icons glyphs (Segoe MDL2 Assets on Windows 10) via the `Icon` style.
- `Dialogs` shows themed windows; don't use `MessageBox` outside startup and shutdown. New windows need `ThemeManager.Attach(this)`, which matches the native title bar to the palette.
- The page title and subtitle come from the `NavItem` and show in the top bar, so views have no heading of their own. `MainWindow` collapses the sidebar by itself on narrow windows.
- Wrap entry forms in a `HeaderedContentControl` with the `FormShell` style: the content scrolls and the `Header` is the always-visible Save bar.
- Attached properties in `Controls/Ui.cs`: `Placeholder`, `Error` (inline message), `IsMoney`, `EmptyText`. Report success with `ViewModelBase.Notify`, which sets `Status` and shows a toast.
- `CanReload` lets F5 rerun `OnActivated()`; leave it false on pages with typed input.
- Charts are custom-drawn in `Controls/Charts.cs`, with no chart package. Their data comes from `DashboardService` using the same classification as `GetTotals`, so charts and totals must agree (`DashboardTrendTests`).
- `docs/tour/tour.ps1` drives the app through UI Automation by button, field and tab names. Renaming those breaks the tour.
- Check layouts at the 1000×600 minimum window size. Save must stay reachable.
- Entry forms derive from `EntryFormBase` and implement `BuildDraft()` and `LoadForEdit()`; it supplies Save / Save & New / Clear / Cancel edit and fills in the shared fields.
- Reports return a UI-independent `ReportTable` (title, group, description, letterhead, key figures `Summary`, `HighlightRows`, totals, notes), which the grid, CSV export, printing, `ReportPdf` and MCP `run_report` all use. A new `ReportKind` needs a `ReportService.Catalogue` entry (group and one-line description) and its key figures. `ReportPdf` (Services) writes the PDF with PDFsharp-MigraDoc pinned to **6.2.4**, the last MIT version; 6.3+ is AGPL with a runtime licence check, so don't upgrade it. It embeds Inter (which has ₹) from the App's font files.

## Tests

`AcceptanceTests` use `TestHost`, which creates a real, migrated and seeded SQLite file per test with a `FixedClock` set to 2026-10-15. `TestHost.Post` confirms warnings automatically; to assert on warnings, call `host.Posting.Post` directly. `TestHost` wires services by hand, so update it when a service constructor changes. The WPF layer has no automated tests.
