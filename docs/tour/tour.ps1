# Live guided tour: drives a practice copy of KashmirExpertise and explains each step. Never touches the real data folder.
param([double]$speed = 1, [string]$practice, [string]$exe, [string]$shots = '', [switch]$check)
$ErrorActionPreference = 'Stop'
if (-not $practice) { $practice = Join-Path $env:TEMP ('BizAccountsPractice\' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }
if (-not $exe) { $exe = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\src\BizAccounts.App\bin\Debug\net10.0-windows\BizAccounts.App.exe')) }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing @"
using System;using System.Collections.Generic;using System.Runtime.InteropServices;using System.Windows.Forms;
public class Native{
 public delegate bool E(IntPtr h,IntPtr l);
 [DllImport("user32.dll")] static extern bool EnumWindows(E e,IntPtr l);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr d,uint f);
 public static List<IntPtr> All(int pid){var o=new List<IntPtr>();EnumWindows((h,l)=>{uint q;GetWindowThreadProcessId(h,out q);if(q==pid&&IsWindowVisible(h))o.Add(h);return true;},IntPtr.Zero);return o;}
}
public class Overlay:Form{ // never takes focus or clicks
 public Overlay(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;}
 protected override bool ShowWithoutActivation{get{return true;}}
 protected override CreateParams CreateParams{get{var c=base.CreateParams;c.ExStyle|=0x08000000|0x20|0x80;return c;}}
}
"@
[void][Native]::SetProcessDPIAware()
$stop = if (-not (Test-Path $exe)) { "The app has not been built yet. Run: dotnet build" } elseif (Get-Process BizAccounts.App, KashmirExpertise -ErrorAction SilentlyContinue) { 'Please close KashmirExpertise first, then start the tour again.' }
if ($check) { "exe=$exe practice=$practice problem=$stop"; exit }
if ($stop) { [void][Windows.Forms.MessageBox]::Show($stop, 'KashmirExpertise tour'); exit 1 }
$A = [Windows.Automation.AutomationElement]; $CT = [Windows.Automation.ControlType]
$VP = [Windows.Automation.ValuePattern]::Pattern; $IP = [Windows.Automation.InvokePattern]::Pattern
$SP = [Windows.Automation.SelectionItemPattern]::Pattern; $XP = [Windows.Automation.ExpandCollapsePattern]::Pattern

$scr = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$cap = New-Object Overlay; $cap.BackColor = [Drawing.Color]::FromArgb(16, 24, 40); $cap.Opacity = 0.94
$cap.SetBounds($scr.Left + [int]($scr.Width * 0.2), $scr.Bottom - 150, [int]($scr.Width * 0.6), 130)
$head = New-Object Windows.Forms.Label; $head.Dock = 'Top'; $head.Height = 44; $head.ForeColor = [Drawing.Color]::FromArgb(140, 180, 255)
$head.Font = New-Object Drawing.Font('Segoe UI Semibold', 12); $head.TextAlign = 'MiddleCenter'
$txt = New-Object Windows.Forms.Label; $txt.Dock = 'Fill'; $txt.ForeColor = 'White'; $txt.Font = New-Object Drawing.Font('Segoe UI', 14); $txt.TextAlign = 'TopCenter'
$cap.Controls.Add($txt); $cap.Controls.Add($head)
$ring = New-Object Overlay; $ring.BackColor = 'Fuchsia'; $ring.TransparencyKey = 'Fuchsia'
$ring.add_Paint({ param($s, $e) $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(245, 120, 20)), 5; $e.Graphics.DrawRectangle($pen, 3, 3, $s.Width - 7, $s.Height - 7) })

function Guard { if ($p) { if ($p.HasExited) { throw 'the practice window was closed' }; if ([Native]::IsIconic($main)) { [void][Native]::ShowWindow($main, 3); Start-Sleep -Milliseconds 700 } } }
function Wait($ms) { Guard; $t = [DateTime]::Now.AddMilliseconds([Math]::Max(120, $ms * $speed)); while ([DateTime]::Now -lt $t) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 } }
$script:section = ''; $script:n = 0
function Say($t, $ms = 3800) { $head.Text = $script:section; $txt.Text = $t; $cap.Refresh(); Write-Output "$($script:section) | $t" | Out-Host; Wait $ms }
function Ring($e) {
  try { $r = $e.Current.BoundingRectangle; if ($r.IsEmpty -or [double]::IsInfinity($r.Width)) { $ring.Hide(); return }
    $ring.SetBounds([int]$r.X - 9, [int]$r.Y - 9, [int]$r.Width + 18, [int]$r.Height + 18); if (-not $ring.Visible) { $ring.Show() }; $ring.Refresh() } catch { $ring.Hide() }
  Wait 650
}
function Snap($name) { if (-not $shots) { return }; $ring.Hide(); Wait 300; $r = $root.Current.BoundingRectangle; $b = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); $g = [Drawing.Graphics]::FromImage($b); $d = $g.GetHdc(); [void][Native]::PrintWindow($main, $d, 2); $g.ReleaseHdc($d); $b.Save("$shots\$name.png"); $g.Dispose() }

# ---- finding things ----
function Items { $root.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) }
function Field($label, $class = 'TextBox') {
  for ($q = 0; $q -lt 12; $q++) {
  $hit = $false
  foreach ($e in (Items)) {
    $c = $e.Current
    if (-not $hit) { if ($c.ControlType -eq $CT::Text -and $c.Name -like "$label*") { $hit = $true } }
    elseif ($c.ClassName -eq $class) { return $e }
  }
  Start-Sleep -Milliseconds 300 }
  throw "field '$label' ($class) not found"
}
function ByName($name, $type, $from = $root) {
  foreach ($e in $from.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, $type))) { if ($e.Current.Name -like $name) { return $e } }
}
# ---- acting ----
function TypeIn($e, $text) { $e.SetFocus(); Wait 150; Ring $e; $v = $e.GetCurrentPattern($VP); if ($speed -ge 0.5) { for ($i = 1; $i -le $text.Length; $i++) { $v.SetValue($text.Substring(0, $i)); Wait 55 } } else { $v.SetValue($text) }; Wait 500 }
function Pick($e, $item) {
  $e.SetFocus(); Ring $e; $x = $e.GetCurrentPattern($XP); $x.Expand(); Wait 900
  $i = ByName $item $CT::ListItem $e
  if (-not $i) { foreach ($w in (Others)) { $i = ByName $item $CT::ListItem $w; if ($i) { break } } }   # grouped lists live in the popup window
  if (-not $i) { $x.Collapse(); throw "option '$item' not found" }
  $i.GetCurrentPattern($SP).Select(); Wait 400; $x.Collapse(); Wait 500
}
function Find($name, $type) { for ($q = 0; $q -lt 12; $q++) { $f = ByName $name $type; if ($f) { return $f }; Start-Sleep -Milliseconds 300 }; throw "'$name' not found" }
function Click($name) { $b = Find $name $CT::Button; if (-not $b) { throw "button '$name' not found" }; $b.SetFocus(); Wait 200; Ring $b; $b.GetCurrentPattern($IP).Invoke(); $ring.Hide(); Wait 900; if ($name -like 'Save*' -and $name -ne 'Save account') { Confirm-IfAsked 'The app double-checks unusual entries. If it is right, press Yes.' } }
function Go($page) { $ring.Hide(); $e = Find $page $CT::ListItem; Ring $e; $e.GetCurrentPattern($SP).Select(); Wait 900; $ring.Hide() }
function Tab($name) { $e = Find $name $CT::TabItem; Ring $e; $e.GetCurrentPattern($SP).Select(); Wait 900; $ring.Hide() }
function Row($text) { foreach ($r in $root.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition $A::ClassNameProperty, 'DataGridRow'))) { foreach ($c in $r.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) { if ($c.Current.Name -eq $text) { $r.GetCurrentPattern($SP).Select(); Ring $r; return } } }; throw "row '$text' not found" }
function Others { foreach ($h in [Native]::All($p.Id)) { if ($h -ne $main) { $A::FromHandle($h) } } }
function Dialog($btn, $pause = 3000) { # press a button in whichever dialog has it
  for ($k = 0; $k -lt 15; $k++) { foreach ($w in (Others)) { $b = ByName $btn $CT::Button $w; if ($b) { Ring $b; Wait $pause; $b.GetCurrentPattern($IP).Invoke(); $ring.Hide(); Wait 900; return } }; Wait 250 }
  throw "dialog button '$btn' not found"
}
function Confirm-IfAsked($why) { Wait 700; foreach ($w in (Others)) { if (ByName 'Yes' $CT::Button $w) { Say $why 3500; Dialog 'Yes' 500; return } elseif (ByName 'OK' $CT::Button $w) { throw 'unexpected error dialog' } } }

# ---- start the practice copy ----
$env:BIZACCOUNTS_HOME = $practice
$p = Start-Process $exe -PassThru
for ($i = 0; $i -lt 60 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 300; $p.Refresh() }
$main = $p.MainWindowHandle; [void][Native]::ShowWindow($main, 3); [void][Native]::SetForegroundWindow($main); Start-Sleep 1
$root = $A::FromHandle($main)
try {
  $cap.Show()
  $section = 'Welcome'; Say 'This is a PRACTICE copy. Your real data is not touched. Please just watch, without using the mouse.' 5000

  $section = '1. Settings - do this once'
  Go 'Settings'; Say 'First, enter your business name.' 2500
  TypeIn (Field 'Business name') 'Practice Shop'; Click 'Save profile'
  Tab 'Accounts'; Say 'Now tell the app how much cash you have today. Click the account.' 3000
  Row 'Cash in Hand'; TypeIn (Field 'Opening balance') '20000'; Click 'Save account'; Say 'The app asks you to confirm. Press Yes.' 1500; Dialog 'Yes' 1500
  Say 'Do the same for your bank balance.' 2000
  Row 'Bank Account'; TypeIn (Field 'Opening balance') '100000'; Click 'Save account'; Dialog 'Yes' 1500; Say 'Both opening balances are saved.' 2500; Snap '1'

  $section = '2. Sales'
  Go 'Sales'; Say 'A customer pays cash. Type the total and press Save.' 3000
  TypeIn (Find 'Sale amount' $CT::Edit) '1500'; Pick (Find 'Payment method' $CT::ComboBox) 'Cash'; Click 'Save'
  Say 'The sale is in the list, and the cash total went up.' 3500
  Say 'Next, a sale on credit: the customer will pay later.' 2800
  TypeIn (Field 'Customer (required') 'Asha Stores'; TypeIn (Find 'Sale amount' $CT::Edit) '4000'
  Pick (Find 'Payment method' $CT::ComboBox) 'Credit'; Say 'Choosing Credit means no money came in yet, so the customer name is needed.' 3500; Click 'Save'; Snap '2'
  Tab 'Customer Receipt'; Say 'Later, Asha Stores pays part of the bill. Use Customer Receipt, not a new sale.' 4000
  TypeIn (Field 'Customer [*]') 'Asha Stores'; TypeIn (Field 'Amount received') '2500'; Click 'Save receipt'
  Say 'Asha Stores now owes only 1,500.' 3000

  $section = '3. Expenses & Drawings'
  Go 'Expenses*'; Say 'Record a business expense: choose the category, amount and payment method.' 3500
  Pick (Field 'Category' 'ComboBox') 'Transport'; TypeIn (Find 'Amount' $CT::Edit) '600'; Click 'Save'
  Say 'Took money for personal use? Change the kind to Drawing.' 3000
  Pick (Find 'Kind' $CT::ComboBox) 'Drawing'; Pick (Field 'Category' 'ComboBox') 'Household'; TypeIn (Find 'Amount' $CT::Edit) '1000'; Click 'Save'
  Say 'A drawing reduces your cash, but it is not counted as a business expense.' 4000; Snap '3'

  $section = '4. Creditors (suppliers)'
  Go 'Creditors'; Say 'First add the supplier.' 2000; Click '*New supplier'
  TypeIn (Field 'Name') 'Sharma Wholesale'; Click 'Save supplier'
  Say 'You bought goods and will pay later: record a Credit purchase.' 3500
  TypeIn (Field 'Amount') '8000'; Pick (Field 'What was bought' 'ComboBox') 'Purchases'; TypeIn (Field 'Supplier invoice') 'SW-101'; Click 'Save'
  Say 'You now owe Sharma Wholesale 8,000.' 3000
  Say 'When you pay, choose Payment.' 2200
  Pick (Field 'Transaction' 'ComboBox') 'Payment'; TypeIn (Field 'Amount') '3000'; Pick (Find 'Payment method' $CT::ComboBox) 'Bank Transfer'; Click 'Save'
  Say 'The balance drops to 5,000. The statement below shows every bill and payment.' 4000; Snap '4'

  $section = '5. Cash & Bank'
  Go 'Cash & Bank'; Say 'You deposit cash in the bank. This is a Contra / Transfer.' 3200
  TypeIn (Field 'Amount') '5000'; TypeIn (Field 'Deposit slip') 'SLIP-22'; Click 'Save transfer'
  Say 'Cash went down and bank went up. It is neither income nor expense.' 4000; Snap '5'

  $section = '6. Special Register'
  Go 'Special Register'; Say 'Use this for loans, advances and notes. Here we lend money to Ravi.' 3500
  Pick (Field 'Classification' 'ComboBox') 'LoanGiven'; TypeIn (Field 'Party / person') 'Ravi'; TypeIn (Field 'Amount') '2000'; Click 'Save'
  Say 'The loan balance at the bottom shows that Ravi owes you 2,000.' 4000; Snap '6'

  $section = '7. Transactions - fixing a mistake'
  Go 'Transactions'; Say 'Every entry is here. Suppose the 600 transport expense was wrong. Select it and open it.' 4500
  Row 'EXP-000001'; Click 'Open selected'; Say 'You can edit the notes here. To correct an amount, void the entry.' 3800
  Dialog 'Void transaction*' 800
  $done = $false
  foreach ($w in (Others)) { if (ByName 'Cancel' $CT::Button $w) { $bx = ByName '*' $CT::Edit $w; Say 'Give a reason. The entry stays on record but no longer counts.' 3000; TypeIn $bx 'Wrong amount'; Dialog 'Void' 800; $done = $true; break } }
  if (-not $done) { throw 'void prompt not found' }
  Dialog 'Close' 2500; Say 'The entry is voided. Now you would enter it again with the right amount.' 4000

  $section = '8. Daily Closing - every evening'
  Go 'Daily Closing'; Say 'The app works out how much cash should be in your drawer.' 3500
  $prev = ''; $exp = ''
  foreach ($e in (Items)) { $nm = $e.Current.Name; if ($nm -eq 'Expected closing cash') { $exp = $prev; break }; if ($e.Current.ControlType -eq $CT::Text) { $prev = $nm } }
  $exp = ($exp -replace '[^0-9.]', ''); if (-not $exp) { throw 'expected cash not read' }
  Say 'Count your cash and type the amount.' 2200; TypeIn (Field 'Physical cash') $exp
  Say 'It matches, so there is no difference. If it did not match, you would write a note.' 4200; Snap '8a'
  Click 'Close day'; Dialog 'Yes' 2500; Say 'The day is locked. Use Reopen day if you must change something.' 4000; Snap '8'

  $section = '9. Reports'
  Go 'Reports'; Say 'Choose a report. It appears straight away.' 2500
  Pick (Find 'Report' $CT::ComboBox) 'Income & Expense Summary'; Say 'This one shows profit or loss. Here it is a loss of 2,500, because more was bought than sold.' 5000; Snap '9'
  Say 'Use Download PDF to save it as a PDF, Print for paper, or Export CSV to open it in Excel.' 4000

  $section = '10. Dashboard'
  Go 'Dashboard'; Say 'Everything at a glance: the result, your money, what you owe and who owes you.' 5000; Snap '10'

  $section = '11. Backup'
  Go 'Settings'; Tab 'Backup*'; Say 'The app backs up by itself when you close it. Use Backup to folder / USB once a week as well.' 5000
  $section = 'Finished'; Say 'That is the whole app. Now open KashmirExpertise and try it yourself.' 4500
  Write-Output 'TOUR OK'
}
catch { Write-Output "TOUR FAILED in '$section': $($_.Exception.Message) line $($_.InvocationInfo.ScriptLineNumber)"; $script:section = 'Failed'; Snap 'fail'; foreach ($w in (Others)) { foreach ($t in $w.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, $CT::Text))) { "dialog text: $($t.Current.Name)" } } }
finally {
  $ring.Close(); $cap.Close()
  foreach ($k in 1..4) { $o = @(Others); if (-not $o.Count) { break }; foreach ($w in $o) { try { $w.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() } catch { } }; Start-Sleep -Milliseconds 500 }
  [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(15000)) { Stop-Process -Id $p.Id -Force }
}
