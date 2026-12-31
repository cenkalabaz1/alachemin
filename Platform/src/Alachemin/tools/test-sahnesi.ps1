# Alachemin'i denemek için sahte "oyun" penceresi: koyu zemin, altta İngilizce altyazı.
# Kullanım: powershell -File tools/test-sahnesi.ps1 [-Lines "Satır 1","Satır 2"] [-Seconds 3]
param([string[]]$Lines = @("We have to leave before the storm hits.", "Grab your gear and meet me at the docks.", "I told you, the bridge is out!"), [int]$Seconds = 3)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$form = New-Object Windows.Forms.Form
$form.Text = "Alachemin Test Sahnesi"; $form.ClientSize = New-Object Drawing.Size(1280, 720)
$form.BackColor = [Drawing.Color]::FromArgb(24, 30, 40); $form.StartPosition = "CenterScreen"
$label = New-Object Windows.Forms.Label
$label.ForeColor = [Drawing.Color]::White; $label.BackColor = [Drawing.Color]::Transparent
$label.Font = New-Object Drawing.Font("Segoe UI", 26, [Drawing.FontStyle]::Bold)
$label.TextAlign = "MiddleCenter"; $label.SetBounds(0, 560, 1280, 110)
$form.Controls.Add($label)
$i = 0; $label.Text = $Lines[0]
$timer = New-Object Windows.Forms.Timer; $timer.Interval = $Seconds * 1000
$timer.Add_Tick({ $script:i = ($script:i + 1) % $Lines.Count; $label.Text = $Lines[$script:i] })
$timer.Start(); [void]$form.ShowDialog()
