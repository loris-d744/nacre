# Retire Nacre du PC et remet le bureau Windows normal.
# Lancé par « Désinstaller Nacre.cmd » ou par Paramètres > Applications > Nacre > Désinstaller.
#   -ToutSupprimer  : efface aussi les réglages (thème, widgets, clé Steam…) sans poser la question
#   -Silencieux     : aucune question, réglages gardés, pas de pause à la fin
param([switch]$ToutSupprimer, [switch]$Silencieux)

# Ce script peut être lancé depuis le dossier qu'il va effacer : on en sort d'abord
Set-Location $env:TEMP

$dest = Join-Path $env:LOCALAPPDATA 'Programs\Nacre'
$exe = Join-Path $dest 'Nacre.exe'
$settings = Join-Path $env:APPDATA 'Nacre'

Write-Host ''
Write-Host '  Désinstallation de Nacre' -ForegroundColor Cyan
Write-Host '  ----------------------------'
Write-Host ''

if (-not $ToutSupprimer -and -not $Silencieux -and (Test-Path $settings)) {
    $r = Read-Host '  Effacer aussi tes réglages (thème, widgets, clé Steam...) ? Tape O pour oui, Entrée pour les garder'
    $ToutSupprimer = $r -match '^(o|oui|y|yes)$'
}

# 1. Fermer Nacre proprement (il remet la barre des tâches Windows)
if (Test-Path $exe) {
    Write-Host '  Fermeture de Nacre...'
    & $exe --quitter
    Start-Sleep -Seconds 3
}
Get-Process Nacre -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

# 2. Par sécurité, remettre la barre des tâches Windows
if (Test-Path $exe) { & $exe --restaurer-barre; Start-Sleep -Seconds 2 }

# 3. Ne plus démarrer avec Windows, retirer le raccourci et l'entrée de Paramètres > Applications
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Nacre' -ErrorAction SilentlyContinue
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' -Name 'Nacre' -ErrorAction SilentlyContinue
schtasks.exe /delete /tn Nacre /f 2>&1 | Out-Null
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'Nacre.lnk') -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Nacre' -Recurse -ErrorAction SilentlyContinue

# 4. Le programme et son cache d'images
Write-Host '  Suppression des fichiers...'
Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $env:TEMP '.net\Nacre') -Recurse -Force -ErrorAction SilentlyContinue # bibliothèques sorties de Nacre.exe
Remove-Item (Join-Path $env:LOCALAPPDATA 'Nacre') -Recurse -Force -ErrorAction SilentlyContinue
if ($ToutSupprimer) { Remove-Item $settings -Recurse -Force -ErrorAction SilentlyContinue }

# 5. Vérifier que la barre des tâches Windows est bien revenue
Add-Type -Namespace MB -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern System.IntPtr FindWindow(string c, string n); [DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr h);'
if (-not [MB.U]::IsWindowVisible([MB.U]::FindWindow('Shell_TrayWnd', $null))) {
    Write-Host "  La barre des tâches ne revient pas : redémarrage de l'Explorateur Windows..."
    Stop-Process -Name explorer -Force
}

Write-Host ''
Write-Host '  Nacre est désinstallé, le bureau Windows est revenu.' -ForegroundColor Green
if (-not $ToutSupprimer -and (Test-Path $settings)) { Write-Host "  Tes réglages sont gardés dans $settings pour une prochaine installation." }
if (-not $Silencieux) { Write-Host ''; Read-Host 'Appuie sur Entrée pour fermer cette fenêtre' | Out-Null }
