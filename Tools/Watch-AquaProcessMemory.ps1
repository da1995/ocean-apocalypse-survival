param([int]$PlayerPid,[string]$OutputPath)
$rows=[Collections.Generic.List[object]]::new()
$start=Get-Date
while($true){
 $p=Get-Process -Id $PlayerPid -ErrorAction SilentlyContinue
 if(-not $p){break}
 $rows.Add([pscustomobject]@{elapsedSeconds=((Get-Date)-$start).TotalSeconds;workingSetBytes=$p.WorkingSet64;privateMemoryBytes=$p.PrivateMemorySize64;cpuSeconds=$p.CPU})
 Start-Sleep -Seconds 1
}
$rows | Export-Csv -LiteralPath $OutputPath -NoTypeInformation
