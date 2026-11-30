param([string]$Path)
$text = [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText($Path, $text, (New-Object System.Text.UTF8Encoding $true))
Write-Host "BOM added to $Path"
