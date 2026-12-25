# Usage: powershell -STA -File build.ps1 <full path of BuildPrimaryMembrane.cs> <full path of the .dwxmz to write>
# Needs DWSIM in %LOCALAPPDATA%\DWSIM and the membrane unit registered.
param($cs,$out)
$d="$env:LOCALAPPDATA\DWSIM"; [Environment]::CurrentDirectory=$d; Set-Location $d
$r='DWSIM.Automation','DWSIM.Interfaces','DWSIM.Thermodynamics','DWSIM.UnitOperations','DWSIM.Drawing.SkiaSharp','DWSIM.SharedClasses','CapeOpen','SkiaSharp','DWSIM.FlowsheetBase','DWSIM.GlobalSettings','DWSIM.XMLSerializer','DWSIM.Thermodynamics.CoolPropInterface' | % { "$d\$_.dll" } | ? { Test-Path $_ }
$r | % { [void][Reflection.Assembly]::LoadFrom($_) }
Add-Type -Path $cs -ReferencedAssemblies ($r+@('System.Core','System.Drawing','System.Windows.Forms','System.Xml','System.Xml.Linq','netstandard'))
try { [Demo]::Run($out) } catch { $_.Exception.ToString() }
