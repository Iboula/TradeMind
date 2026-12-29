# Export MT5 hebdomadaire pour le test en avant du Nasdaq (spec 016). Lecture seule, aucun ordre.
# A lancer dans C:\Dev\TradeMind, venv active, MT5 ouvert sur la demo :
#   powershell -ExecutionPolicy Bypass -File .\scripts\export-nas100-forward.ps1

$From = "2026-12-01"   # un mois avant le depart du test : rien avant le 1er janvier 2027 n'est juge
$To   = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd")
$Out  = "data\mt5\forward"
New-Item -ItemType Directory -Force -Path $Out | Out-Null

& trademind-mt5 specs --symbol "NAS100." --instrument NAS100 --out $Out
if ($LASTEXITCODE -ne 0) { Write-Host "ECHEC specs" -ForegroundColor Red; exit 1 }
& trademind-mt5 bars --symbol "NAS100." --instrument NAS100 --timeframe M1 --from $From --to $To --out $Out
if ($LASTEXITCODE -ne 0) { Write-Host "ECHEC bars" -ForegroundColor Red; exit 1 }

$Archive = "data\mt5\nas100-forward-$To.zip"
Compress-Archive -Path (Get-ChildItem $Out -File | Where-Object { $_.Name -like "NAS100*" }).FullName -DestinationPath $Archive -Force
Write-Host "Archive : $Archive. Envoie-la dans le projet." -ForegroundColor Green
