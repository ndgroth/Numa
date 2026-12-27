#requires -Version 5.1
#requires -RunAsAdministrator
# Only this small helper runs elevated. The reader and database stay under their usual user.
[CmdletBinding(DefaultParameterSetName='Allow')]
param(
    [Parameter(ParameterSetName='Allow', Mandatory)][ipaddress]$Address,
    [Parameter(ParameterSetName='Remove', Mandatory)][switch]$Remove
)
$ErrorActionPreference = 'Stop'
$name = 'Numa.HomeReader.HTTPS.5443'
$label = 'Numa TV reader (private network only)'
$rule = Get-NetFirewallRule -Name $name -ErrorAction SilentlyContinue
if ($rule -and $rule.DisplayName -ne $label) { throw 'Unexpected firewall rule owner.' }
if ($Remove) {
    if ($rule) { $rule | Remove-NetFirewallRule }
    return
}
$ip = $Address.IPAddressToString
if ($ip -notmatch '^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)') { throw 'Expected a private IPv4 address.' }
$binding = @(Get-NetIPAddress -IPAddress $ip -AddressFamily IPv4 -AddressState Preferred)
if ($binding.Count -ne 1 -or (Get-NetConnectionProfile -InterfaceIndex $binding[0].InterfaceIndex).NetworkCategory -ne 'Private') {
    throw 'The home address must be active on a private network.'
}
$prefix = $binding[0].PrefixLength
if ($prefix -lt 8 -or $prefix -gt 30) { throw 'Unexpected home subnet.' }
$bytes = $Address.GetAddressBytes()
for ($i = $prefix; $i -lt 32; $i++) {
    $bytes[$i -shr 3] = $bytes[$i -shr 3] -band (255 -bxor (128 -shr ($i % 8)))
}
$subnet = ($bytes -join '.') + "/$prefix"
$program = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
$tcp = Get-NetTCPConnection -LocalPort 5443 -State Listen -LocalAddress $ip
if ((Get-Process -Id $tcp.OwningProcess).Path -ne $program) { throw 'The reader must be running first.' }
$settings = @{
    Name=$name; Direction='Inbound'; Action='Allow'; Profile='Private'; Enabled='True'
    Program=$program; Protocol='TCP'; LocalPort=5443; LocalAddress=$ip; RemoteAddress=$subnet
    InterfaceAlias=$binding[0].InterfaceAlias; EdgeTraversalPolicy='Block'
}
if ($rule) { Set-NetFirewallRule @settings }
else { New-NetFirewallRule @settings -DisplayName $label | Out-Null }
