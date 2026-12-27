#requires -Version 7.4
# Request one DNS-validated certificate. No DNS credentials are stored on the PC.
[CmdletBinding(DefaultParameterSetName='Prepare')]
param(
    [Parameter(Mandatory)][string]$DnsName,
    [Parameter(ParameterSetName='Prepare')][switch]$AcceptLetsEncryptTerms,
    [Parameter(ParameterSetName='Prepare')][switch]$Renew,
    [Parameter(ParameterSetName='Finish', Mandatory)][switch]$Complete
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
. (Join-Path $PSScriptRoot 'Numa-Home.ps1')
if (!(Test-NumaHomeHostname $DnsName)) { throw 'Supply one DNS hostname without a port, wildcard or URL scheme.' }
$DnsName = $DnsName.ToLowerInvariant()
$numaHome = Join-Path $numaLocal 'home'
$workspace = Join-Path $numaHome 'acme'
$account = Join-Path $workspace 'account'
$config = Join-Path $numaHome 'trusted.json'
$pfx = Join-Path $numaHome 'trusted.pfx'
foreach ($file in $account,$config,$pfx) { Assert-NumaPath $file }
if (![IO.File]::Exists((Join-Path $numaHome 'tv.pfx'))) { throw 'Start the home reader before configuring a DNS name.' }
if ([IO.File]::Exists($config) -and ([IO.File]::ReadAllText($config) | ConvertFrom-Json).hostname -ne $DnsName) {
    throw 'Another TV hostname is already configured.'
}
[void][IO.Directory]::CreateDirectory($account)
Set-NumaPrivateAccess $workspace -Directory
$module = Join-Path $workspace 'Posh-ACME\4.37.1\Posh-ACME.psd1'
Assert-NumaPath $module
if (![IO.File]::Exists($module)) {
    Save-PSResource -Name Posh-ACME -Version 4.37.1 -Path $workspace -Repository PSGallery -TrustRepository
}

function Install-NumaCertificate([string]$Source) {
    Assert-NumaPath $Source $account
    $password = Get-NumaPassword 'tv-trusted-pfx.txt'
    $certs = [Security.Cryptography.X509Certificates.X509Certificate2Collection]::new()
    $chain = [Security.Cryptography.X509Certificates.X509Chain]::new()
    $temp = Join-Path $numaHome ([Guid]::NewGuid().ToString('N') + '.pfx')
    $manifest = "$temp.json"
    try {
        [IO.File]::Copy($Source, $temp)
        $certs.Import($temp, $password, [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
        $leaves = @($certs | Where-Object HasPrivateKey)
        $chain.ChainPolicy.ExtraStore.AddRange($certs)
        [void]$chain.ChainPolicy.ApplicationPolicy.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
        if ($leaves.Count -ne 1 -or $certs.Count -lt 2 -or
            !$leaves[0].MatchesHostname($DnsName, $false, $false) -or !$chain.Build($leaves[0])) {
            throw 'The downloaded server certificate did not pass the hostname, key and certificate chain checks.'
        }
        [IO.File]::WriteAllText($manifest, (@{version=1;hostname=$DnsName} | ConvertTo-Json -Compress), $numaUtf8)
        $lock = Enter-NumaLock -WaitSeconds 10
        try {
            [IO.File]::Move($temp, $pfx, $true)
            [IO.File]::Move($manifest, $config, $true)
        } finally { $lock.Dispose() }
        Write-Host "Verified $DnsName. Certificate expires $($leaves[0].NotAfter.ToString('yyyy-MM-dd'))."
        Write-Host 'Run scripts\Start-TV.ps1 -Restart to load it.'
    } finally {
        $chain.Dispose()
        foreach ($cert in $certs) { $cert.Dispose() }
        [IO.File]::Delete($temp)
        [IO.File]::Delete($manifest)
    }
}

if (Get-Module Posh-ACME) { throw 'Use a fresh PowerShell process to isolate the home reader ACME account.' }
$previous = $env:POSHACME_HOME
try {
    $env:POSHACME_HOME = $account
    Import-Module $module
    if (!(Get-PAServer)) { Set-PAServer LE_PROD | Out-Null }
    if ((Get-PAServer).location -ne 'https://acme-v02.api.letsencrypt.org/directory') {
        throw 'Unexpected ACME directory.'
    }
    if (!(Get-PAAccount)) {
        if (!$AcceptLetsEncryptTerms) { throw "Review $((Get-PAServer).meta.termsOfService) before using -AcceptLetsEncryptTerms." }
        New-PAAccount -AcceptTOS | Out-Null
    }
    $order = Get-PAOrder -Name $DnsName
    if ($order -and ($order.MainDomain -ne $DnsName -or $order.SANs.Count -gt 0)) { throw 'Unexpected certificate names.' }
    if ($order -and $order.status -eq 'valid' -and !$Renew -and !$Complete) {
        Write-Host "A certificate already exists. Use -Renew when due ($($order.RenewAfter)) or -Complete to reinstall."
        return
    }
    if (!$Complete -and (!$order -or $order.status -eq 'invalid' -or
        ($Renew -and $order.status -eq 'valid') -or ($order.status -eq 'pending' -and [DateTimeOffset]::Parse($order.expires) -lt [DateTimeOffset]::UtcNow))) {
        $pass = [Net.NetworkCredential]::new('', (Get-NumaPassword 'tv-trusted-pfx.txt' -Create)).SecurePassword
        $order = New-PAOrder -Domain $DnsName -Name $DnsName -Plugin Manual -PluginArgs @{ManualNonInteractive=$true} -DnsSleep 5 -PfxPassSecure $pass -UseModernPfxEncryption -AlwaysNewKey -Force
    }
    if (!$order) { throw 'Prepare a certificate request before completing it.' }
    if ($order.status -ne 'valid') { $order = Get-PAOrder -Name $DnsName -Refresh }
    if ($order.status -eq 'pending') {
        $auth = $order | Get-PAAuthorization
        $challenge = $auth.challenges | Where-Object type -eq 'dns-01'
        if (!$challenge.token) { throw 'No DNS challenge available.' }
        $value = Get-KeyAuthorization -Token $challenge.token -ForDNS
        $label = "_acme-challenge.$DnsName"
        if (!$Complete) {
            Write-Host "Add TXT $label with the following public validation value and then run with -Complete."
            Write-Host $value
            return
        }
        $answers = Resolve-DnsName -Name $label -Type TXT -DnsOnly
        if ($answers.Strings -cnotcontains $value) { throw "The correct TXT value is not visible yet for $label." }
        $order | Submit-ChallengeValidation | Out-Null
        $order = Get-PAOrder -Name $DnsName -Refresh
    }
    if (!$Complete) { Write-Host 'Run with -Complete to finish this order.'; return }
    $finalizing = $order.status -eq 'ready'
    if ($finalizing) {
        $order | Submit-OrderFinalize | Out-Null
        $order = Get-PAOrder -Name $DnsName -Refresh
    }
    if ($order.status -ne 'valid') { throw "Order status is $($order.status). The running reader was left alone." }
    $certificate = if (!$finalizing -and $order.CertExpires) { $order | Get-PACertificate }
    if (!$certificate) { $certificate = $order | Complete-PAOrder }
    Install-NumaCertificate $certificate.PfxFullChain
} finally {
    Remove-Module Posh-ACME -ErrorAction SilentlyContinue
    $env:POSHACME_HOME = $previous
}
