# Using KashmirExpertise from an AI agent (Claude Code, OpenCode)

`KashmirExpertise.Mcp.exe` lets an AI agent work with your books by typing in plain words, e.g.
"add 200 in sales today, paid cash". It is an MCP server: the agent starts it in the background and calls its tools.
Every entry goes through the same checks as the app's Save button (closed days, balances, duplicates, numbering,
history), so an agent can't put anything into the books that the app itself would refuse.

Keep `KashmirExpertise.Mcp.exe` in the same folder as `KashmirExpertise.exe`. It uses the same books as the app
(`%LOCALAPPDATA%\KashmirExpertise` on each PC). The app can stay open: new entries appear in it within about 2 seconds on the Dashboard, Transactions and Reports pages (other pages show them when you go back to them).

## Set it up on a new PC (e.g. a friend's)

1. **Install the app.** Download `KashmirExpertise-Setup.exe` from the
   [releases page](https://github.com/MalikMomin97/KashmirExpertise/releases/latest) and run it (if Windows says
   "protected your PC": More info → Run anyway). It installs to `%LOCALAPPDATA%\KashmirExpertise.App`, with
   `KashmirExpertise.Mcp.exe` in its `current` folder, and keeps itself up to date.
2. **Open the app once.** Enter the business name and opening balances in Settings. This creates the books.
3. **Install your AI agent** (one of these), with your own account:
   - **OpenCode:** install Node.js (LTS) from nodejs.org, then in Command Prompt: `npm install -g opencode-ai`,
     then `opencode auth login` to choose an AI provider.
   - **Claude Code:** in PowerShell: `irm https://claude.ai/install.ps1 | iex`, then run `claude` once to sign in.
4. **Connect it.** OpenCode: in the app, **Settings → About → Connect OpenCode** (it runs `Connect-OpenCode.cmd`,
   which ships next to the app). It finds
   `KashmirExpertise.Mcp.exe` by itself and adds it to OpenCode's settings, keeping (and backing up) the existing
   ones. At the end it should list **kashmir … connected**. Claude Code: run the `claude mcp add` command under
   "Doing it by hand" below.
5. **Use it.** Open Command Prompt, type `opencode` (or `claude`) and write e.g. `add 200 in sales today, paid cash`.

The installed path stays the same across updates, so the connection keeps working. If you use a portable copy
instead and move its folder, connect it again. Updates can't replace `KashmirExpertise.Mcp.exe` while the agent is
running it: the app asks you to close the agent first, and doesn't apply a waiting update at start while it runs.

The installer for friends is OpenCode-only and carries the plain-text `OpenCode Setup Guide.txt` instead of this file.

### Doing it by hand

**OpenCode:** add this to `%USERPROFILE%\.config\opencode\opencode.json` (double every backslash), then check
with `opencode mcp list`:

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "kashmir": {
      "type": "local",
      "command": ["C:\\KashmirExpertise\\KashmirExpertise.Mcp.exe"],
      "enabled": true
    }
  }
}
```

**Claude Code:** `claude mcp add --scope user kashmir -- "C:\KashmirExpertise\KashmirExpertise.Mcp.exe"`, check with `claude mcp list`.

To try it on practice data first, add an environment setting `BIZACCOUNTS_HOME` pointing at a practice folder
(`"environment"` in OpenCode's config, `--env` / `"env"` in Claude Code's).

### If something goes wrong

| Problem | Fix |
|---|---|
| kashmir shows **failed** | The exe path is wrong, or the files are blocked: redo step 1 and run the Connect file again. |
| "the books cannot be opened safely" | Open `KashmirExpertise.exe` once; it repairs or restores the books. |
| The agent can't answer even simple questions | Its model or provider isn't set up. In OpenCode choose a working model with `/models`. This isn't the connector. |
| "Close the KashmirExpertise app first" | Restore and Delete all data only run while the app is closed. |

## What you can say

| You type | What happens |
|---|---|
| add 200 in sales today, paid cash | Sale SAL-… in Cash in Hand |
| sold 1500 to Rahul, 500 by UPI, rest on credit | Split sale, 1000 on Rahul's account |
| Rahul paid 800 cash | Customer receipt |
| expense 150 for tea, cash | Expense (if there is no Tea category, the agent suggests one or asks to add it) |
| took 2000 cash for home | Drawing (not a business expense) |
| put 1000 into savings | Saving: Cash in Hand → Savings Pool |
| paid 400 for repairs from savings | Expense paid out of Savings Pool (not out of cash) |
| how much is in savings and what did I spend from it this month? | Savings balance, saved, spent by category |
| deposited 5000 cash in the bank, slip 44 | Transfer (contra) |
| Ali Traders bill 5000 on credit, invoice A-77, due in 15 days | Credit purchase (adds the supplier if asked) |
| paid Ali Traders 2000 by bank | Supplier payment |
| lent Imran 700 cash | Special register: loan given |
| change SAL-000035 to 250 and make it UPI | Edits the entry, same number |
| void EXP-000017, entered twice / delete SAL-000040 | Void keeps it on record; delete erases it |
| what did we sell this month? what do we owe suppliers? | Totals and balances |
| run the expenses by category report for November and save it as CSV on the desktop | Report + CSV file |
| make a PDF of last month's income & expense summary on the desktop | Report + PDF file |
| close today, counted cash is 4,250 | Daily closing (asks for a note if cash differs) |
| add a PhonePe payment method going to the bank account | Setup change |
| make a backup to E:\ | Verified backup |

If you don't say how something was paid, the agent asks. If the app would show a warning (possible duplicate, a
balance going below zero, a backdated entry), the agent tells you and saves only if you agree.

## Good to know

- Entries made this way show "(AI agent)" in each entry's history and in Settings → Audit log.
- Restore and Delete all data only work while the app is closed, and only if you ask for them in so many words. Delete all
  data also needs you to type DELETE. Both keep a safety backup.
- The app itself stays offline. The agent, though, sends what you type and the tools' answers (amounts, names,
  balances) to its AI provider (Anthropic for Claude Code; whichever provider you chose in OpenCode).
- Claude Code asks before each tool use unless you allow it. You can allow the safe read-only tools and keep asking for the rest.
