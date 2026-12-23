# Builds ShadeDuelist.dll twice: Output\Client and Output\Server.
# References are the ATT game + MelonLoader assemblies plus SyncLib from the game's Mods folder.
param([string]$Game = (Join-Path ([Environment]::GetFolderPath("Desktop")) "ATT\A Township Tale"))
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = 'C:\Program Files\Unity\Hub\Editor\2020.3.23f1\Editor\Data\Tools\Roslyn\csc.exe'
$managed = Join-Path $Game 'A Township Tale_Data\Managed'
$refs = @(Get-ChildItem $managed -Filter *.dll | Where-Object { $_.Name -notmatch '^(System\.Private|Mono\.Cecil)' } | ForEach-Object { "/reference:`"$($_.FullName)`"" })
$refs += "/reference:`"$Game\MelonLoader\net35\MelonLoader.dll`""
$refs += "/reference:`"$Game\MelonLoader\net35\0Harmony.dll`""

# SyncLib: the game's Mods folder, or a launcher mod pack folder.
$syncLib=@('Mods','Modpacks\Sheikah') | ForEach-Object { Join-Path $Game "$_\SyncLib.dll" } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (!$syncLib) {throw "Missing SyncLib in $Game\Mods or $Game\Modpacks\Sheikah"}
$refs += "/reference:`"$syncLib`""

foreach ($role in 'Client', 'Server') {
  $out = Join-Path $root "Output\$role"
  New-Item -ItemType Directory -Force $out | Out-Null
  $sources = @(Get-ChildItem (Join-Path $root 'Source\Shared'), (Join-Path $root "Source\$role") -Filter *.cs | ForEach-Object { "`"$($_.FullName)`"" })
  $rsp = @('/nologo', '/target:library', '/langversion:latest', '/nostdlib+', '/optimize+', '/nowarn:0649,0169,0414', "/define:$($role.ToUpper())") + $refs
  $bundle=Join-Path $root 'Bundle\hearthring'
  if(!(Test-Path -LiteralPath $bundle)){throw "Missing $bundle"}
  $rsp += "/resource:`"$bundle`",Hearthring.Bundle"
  if($role -eq 'Client'){$rsp += "/resource:`"$(Join-Path $root 'Bundle\difficulty-board.png')`",Hearthring.DifficultyBoard"}
  $rsp += "/out:`"$out\ShadeDuelist.dll`""
  $rsp += $sources
  $rspPath = Join-Path $out 'build.rsp'
  Set-Content -Path $rspPath -Value $rsp -Encoding UTF8
  & $csc "@$rspPath"
  if ($LASTEXITCODE -ne 0) { throw "$role build failed" }
  $hash = (Get-FileHash "$out\ShadeDuelist.dll" -Algorithm SHA256).Hash
  Write-Host "$role OK  $out\ShadeDuelist.dll  sha256 $hash"
}