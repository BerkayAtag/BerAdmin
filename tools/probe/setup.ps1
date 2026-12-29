$address = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`r`n$address beradmin-target.lab.test`r`n$address beradmin-target"
New-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Lsa' -Name DisableLoopbackCheck -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters' -Name DisableStrictNameChecking -Value 1 -PropertyType DWord -Force | Out-Null
Restart-Service LanmanServer -Force
"ADDRESS=$address" >> $env:GITHUB_ENV
