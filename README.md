# KashmirExpertise — Local Desktop Business Accounting

Owner: Faizan. (The code and project names keep the original working name, BizAccounts.)

A Windows desktop app built from the *Local Desktop Business Accounting SRS v2.0*. It tracks daily sales, expenses and expenditure, drawings, savings, creditors, cash and bank, and contra entries. All data stays in one local SQLite file, and no internet or database server is needed.

**Stack:** C# / .NET 10 · WPF (MVVM, CommunityToolkit.Mvvm) · EF Core 10 + SQLite · xUnit

## Run

```powershell
dotnet run --project src/BizAccounts.App          # start the app
dotnet test                                       # 29 acceptance tests (SRS §13)
dotnet publish src/BizAccounts.App -c Release -r win-x64 --self-contained -o publish   # deployable folder
```

Data location: `%LOCALAPPDATA%\KashmirExpertise\Data\business.db` (an older `%LOCALAPPDATA%\BizAccounts` folder is renamed to this on first start). Backups are written to `%LOCALAPPDATA%\KashmirExpertise\Backups`: a morning backup every day at 6:00 (kept 30 days, through a Windows scheduled task, caught up when the app opens if missed), one on exit, and manual ones. Settings → Backup & restore also has **Delete all data**, which asks twice and keeps a safety backup.

**Install and updates:** friends install `KashmirExpertise-Setup.exe` from the [releases page](https://github.com/MalikMomin97/KashmirExpertise/releases/latest). The installed app checks for new releases when it opens, downloads them in the background and offers *Restart to update* (Settings → About to check by hand or switch it off). To publish a version: `.\release.ps1 -Version 1.6.1 -Publish -Notes notes.md`.

**AI agents:** `KashmirExpertise.Mcp.exe` lets Claude Code, OpenCode or any MCP client run the books in plain words ("add 200 in sales today, paid cash"). Setup and examples: [docs/AI-Agents.md](docs/AI-Agents.md).
To use a separate data folder (for testing, or a second business), set the environment variable `BIZACCOUNTS_HOME` to that folder.

## Solution layout (layered, NFR-005)

| Project | Responsibility |
|---|---|
| `BizAccounts.Domain` | Entities, enums, `Money` helper (amounts stored as integer **paise**, never floating point) |
| `BizAccounts.Data` | `AppDbContext`, EF Core migrations, indexes/constraints, first-run seed data, health check |
| `BizAccounts.Services` | Posting engine and business rules, balances, daily closing, dashboard, reports, backup/restore |
| `BizAccounts.App` | WPF UI: one view + view model per module |
| `tests/BizAccounts.Tests` | Acceptance tests against a real SQLite file |

## How the accounting works

- Every transaction is a `Txn` header plus signed `TxnLine` money movements (+ in / − out) per account.
- All balances are derived from posted transactions, so none are stored and none can drift (NFR-007).
- **Payment method ≠ account (FR-113):** "Cash", "Google Pay / UPI" etc. are each mapped to a real money account. "Credit" maps to no account, which records the unpaid portion.
- **Contra and Saving** are transfers between your own accounts, so they never count as income or expense.
- **Drawings and Savings** are shown separately and are not counted in operating expenses.
- **Credit purchase** counts as the expense. Paying the supplier later only reduces the amount owed, so it never creates a second expense.
- The **Business result** is net sales minus operating expenses. The **workbook-style figure** (Sales − Saving − Expense − Drawing − Expenditure) appears next to it only for comparison (§16.3).
- **No silent changes:** posted entries are voided with a reason, never deleted. Only descriptive fields can be edited, and every post, void and edit goes to the audit log.
- **Daily closing** locks a date. Changes after that require reopening the day, and the reopen reason is audited.
- **Validation:** checks future dates, account opening dates, split totals, duplicate invoices, closed days, and contra entries where source and destination are the same account. Configurable warn/block policies cover negative balances and supplier overpayment. Warnings for backdated and possibly duplicate entries ask for confirmation.

## SRS coverage (first release)

| Area | Status |
|---|---|
| Setup: profile, financial year, accounts, opening balances, categories, payment methods (FR-001–005, FR-110–113) | Done |
| Sales, split/credit, line items, returns linked to the sale, customer receipts (FR-010–016) | Done |
| Expenses, expenditure with accounting treatment, drawings including goods, savings (FR-020–032, FR-100, FR-120) | Done |
| Creditors: master, credit purchase, payment, credit note, statement, due/overdue (FR-040–045) | Done |
| Cash/bank receipts and payments, cashbook/bankbook, contra (FR-050–064) | Done |
| Daily closing, cash count, difference + note, optional adjustment, close/reopen (FR-070–074) | Done |
| Search, details, audit history, numbering, duplicate warning (FR-080–084) | Done |
| Dashboard with balances, creditors and 14-day trend (FR-090–094) | Done |
| Special register: memo, items, loans/advances with party balances (FR-121–123) | Done |
| Accounting period vs transaction date (FR-130–131) | Done |
| 15 reports grouped by area, with key figures, period presets, Download PDF (letterhead, page numbers), print and CSV export | Done |
| Manual/automatic backup with verification, retention, external copy; restore with safety backup; corruption detection (NFR-011–015) | Done |

### Not yet done / open questions from SRS §15 / §16.10
- Login/PIN, and encrypting the database file (§11.1 says "should consider").
- Native `.xlsx` and PDF export. CSV and print-to-PDF cover this for now.
- Saving a **monthly savings settlement** as its own record. Right now it is the *Savings Summary* report run for the month.
- Currency is assumed to be INR (A-01). The negative-balance policy defaults to **Warn** (A-13).
- Please confirm the meaning of *Saving*, *Expenditure* and *IC Advertisers* (§16.10). The current design handles them as a savings pool, a category with its own treatment, and the Special Register.
