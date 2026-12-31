# Dot-sourced after Start-Local.ps1. The home reader uses the same process
# ownership checks, build and database, with a separate marker and runtime.
function Test-NumaPrivateAddress([string]$Address) {
    $ip = $null
    return [Net.IPAddress]::TryParse($Address, [ref]$ip) -and $ip.ToString() -eq $Address -and
        $Address -match '^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)'
}

function Get-NumaHomeNetwork([string]$Address) {
    $matchesNetwork = @(foreach ($profile in Get-NetConnectionProfile -ErrorAction Stop) {
        if ($profile.NetworkCategory -ne 'Private') { continue }
        $network = Get-NetIPConfiguration -InterfaceIndex $profile.InterfaceIndex
        if (!$network.IPv4DefaultGateway) { continue }
        foreach ($ip in $network.IPv4Address) {
            if ((Test-NumaPrivateAddress $ip.IPAddress) -and (!$Address -or $Address -eq $ip.IPAddress)) {
                [pscustomobject]@{ Address=$ip.IPAddress; Alias=$profile.InterfaceAlias; Prefix=$ip.PrefixLength }
            }
        }
    })
    if ($matchesNetwork.Count -ne 1) {
        throw 'Connect to your private home network. If more than one is active, specify -Address with the PC address on that network.'
    }
    return $matchesNetwork[0]
}

function Get-NumaHomeProcess {
    $numaWebMarker = Join-Path $numaLocal 'home\reader-process.json'
    $numaRuntime = Join-Path $numaLocal 'home\reader-runtime'
    $numaWebPort = 5443
    Assert-NumaPath $numaWebMarker
    if (![IO.File]::Exists($numaWebMarker)) { return }
    $address = ([IO.File]::ReadAllText($numaWebMarker) | ConvertFrom-Json).address
    if (!(Test-NumaPrivateAddress $address)) { throw 'Unexpected home reader address in the ownership record.' }
    $numaUrl = "https://$($address):$numaWebPort"
    if (!(Get-NumaWebRecord).slot) { throw 'Missing home reader runtime slot.' }
    Get-NumaWebProcess -HomeAddress $address
}

function Test-NumaHomeHostname([string]$Name) {
    # Only ASCII DNS labels can be used as SNI configuration keys. No alias,
    # IP literal, wildcard, port or configuration delimiter is accepted.
    return $Name.Length -le 253 -and $Name -cmatch '\A(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z' -and
        [Uri]::CheckHostName($Name) -eq [UriHostNameType]::Dns
}

function Get-NumaTrustedCertificate {
    $config = Join-Path $numaHome 'trusted.json'
    $path = Join-Path $numaHome 'trusted.pfx'
    Assert-NumaPath $config
    Assert-NumaPath $path
    if (![IO.File]::Exists($config)) { return }
    # Windows PowerShell accepts duplicate keys and unwraps single-element
    # arrays. Accept only the two literal fields in the version 1 document.
    $version = '"version"\s*:\s*1'
    $hostname = '"hostname"\s*:\s*"(?<name>[A-Za-z0-9.-]+)"'
    $pair = "(?:$version\s*,\s*$hostname|$hostname\s*,\s*$version)"
    if ([IO.FileInfo]::new($config).Length -gt 1024 -or
        [IO.File]::ReadAllText($config) -cnotmatch "\A\s*\{\s*$pair\s*\}\s*\z" -or
        !(Test-NumaHomeHostname $Matches.name)) {
        throw 'Invalid TV hostname configuration. Expected trusted.json version 1 with one DNS hostname.'
    }
    $name = $Matches.name.ToLowerInvariant()
    if (![IO.File]::Exists($path)) { throw 'The configured TV hostname needs local\home\trusted.pfx.' }
    $password = Get-NumaPassword 'tv-trusted-pfx.txt'
    $flags = [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet
    $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($path, $password, $flags)
    try {
        $now = Get-Date
        $dns = $cert.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::DnsFromAlternativeName, $false)
        $usage = $cert.Extensions['2.5.29.37']
        if (!$cert.HasPrivateKey -or $cert.NotBefore -gt $now -or $cert.NotAfter -le $now -or $dns -ne $name -or
            ($usage -and $usage.EnhancedKeyUsages.Value -notcontains '1.3.6.1.5.5.7.3.1')) {
            throw "A current server certificate with a private key and matching DNS name is required for $name."
        }
        return @{ Hostname=$name; Thumbprint=$cert.Thumbprint; Path=$path; Password=$password; Expires=$cert.NotAfter }
    } finally { $cert.Dispose() }
}

function Show-NumaCertificateStatus($Record) {
    try { $trusted = Get-NumaTrustedCertificate }
    catch {
        Write-Warning 'Check the TV certificate files and expiry date before the next restart.'
        return
    }
    if (!$trusted -or $trusted.Thumbprint -ne $Record.trustedCertificate) {
        Write-Warning 'The running TV hostname certificate differs from the configuration. Check it before restarting.'
        return
    }
    $expires = $trusted.Expires
    $renew = $expires.AddDays(-31)
    Write-Host "TV certificate expires $($expires.ToString('yyyy-MM-dd')). Plan manual DNS renewal by $($renew.ToString('yyyy-MM-dd'))."
    if ($renew -le (Get-Date)) {
        Write-Warning "Renew the TV certificate: pwsh -File scripts/Set-TVCertificate.ps1 -DnsName $($trusted.Hostname) -Renew"
    }
}

function New-NumaPairingCode([string]$Path) {
    Assert-NumaPath $Path
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $bytes = [byte[]]::new(4)
        do {
            $random.GetBytes($bytes)
            $number = [BitConverter]::ToUInt32($bytes, 0)
        } while ($number -ge 4200000000)
        $code = ($number % 100000000).ToString('D8')
        $tmp = "$Path.$([Guid]::NewGuid().ToString('N')).tmp"
        [IO.File]::WriteAllText($tmp, $code, $numaUtf8)
        if ([IO.File]::Exists($Path)) { [IO.File]::Replace($tmp, $Path, [NullString]::Value) }
        else { [IO.File]::Move($tmp, $Path) }
        Write-Host "One-time TV code: $code (valid for 90 minutes)"
    } finally {
        $random.Dispose()
        if ($tmp) { [IO.File]::Delete($tmp) }
    }
}

function Get-NumaHomeCertificate([string]$Address, [string]$Path, [string]$Password, [switch]$ReuseOnly) {
    # Store only in the user-private home directory. Never install a root or
    # change the system's trust store. Issue a new certificate on IP changes.
    Assert-NumaPath $Path
    if ([IO.File]::Exists($Path)) {
        $flags = [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet
        $existing = [Security.Cryptography.X509Certificates.X509Certificate2]::new($Path, $Password, $flags)
        try {
            $requiredUntil = if ($ReuseOnly) { Get-Date } else { (Get-Date).AddDays(7) }
            if ($existing.Subject -eq "CN=$Address" -and $existing.NotBefore -le (Get-Date) -and $existing.NotAfter -gt $requiredUntil -and $existing.HasPrivateKey) {
                return $existing.Thumbprint
            }
        } finally { $existing.Dispose() }
    }
    if ($ReuseOnly) { throw 'The verified home certificate is unavailable.' }
    $key = [Security.Cryptography.RSACng]::new(2048)
    try {
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
            "CN=$Address", $key, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $names = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $names.AddIpAddress([Net.IPAddress]::Parse($Address))
        $request.CertificateExtensions.Add($names.Build())
        $usage = [Security.Cryptography.OidCollection]::new()
        [void]$usage.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
        $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($usage, $false))
        $now = [DateTimeOffset]::UtcNow
        $cert = $request.CreateSelfSigned($now.AddMinutes(-5), $now.AddDays(365))
        try {
            $pfx = $cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $Password)
            [IO.File]::WriteAllBytes($Path, $pfx)
            return $cert.Thumbprint
        } finally { $cert.Dispose() }
    } finally { $key.Dispose() }
}

function Wait-NumaHomeReady($Process, [string]$Address) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($Process.HasExited) { throw "Home reader stopped during startup (exit $($Process.ExitCode))." }
        try {
            $status = Invoke-WebRequest -Method Head -Uri "http://127.0.0.1:$numaWebPort/health/ready" -TimeoutSec 3 -UseBasicParsing
        } catch { $status = $null }
        if ($status -and $status.StatusCode -eq 200) {
            if ((Get-NumaWebProcess -HomeAddress $Address).Id -ne $Process.Id) { throw 'Home reader ownership changed.' }
            return
        }
        Start-Sleep -Milliseconds 400
    } while ($timer.Elapsed.TotalSeconds -lt 100)
    throw 'The home reader did not become ready in time.'
}

function New-NumaHomeLaunch([string]$Dll, [string]$Address, [string]$Password, [switch]$Recovery) {
    $trusted = Get-NumaTrustedCertificate
    $certPath = Join-Path $numaHome 'tv.pfx'
    $secret = Get-NumaPassword 'tv-pfx.txt' -Create:(!$Recovery)
    $thumbprint = Get-NumaHomeCertificate $Address $certPath $secret -ReuseOnly:$Recovery
    $vars = @{
        'ASPNETCORE_ENVIRONMENT' = 'Home'
        'DOTNET_ENVIRONMENT' = 'Home'
        'AllowedHosts' = "127.0.0.1;$Address"
        'Kestrel__Certificates__Default__Path' = $certPath
        'Kestrel__Certificates__Default__Password' = $secret
        'Numa__ReaderCookieApplication' = "Numa.Home.$thumbprint"
        'Numa__Home__PairingFile' = $pairingFile
        'Numa__DeviceProfiles' = 'true'
        'Numa__Database__ConnectionString' = "Host=127.0.0.1;Port=$numaPort;Database=$numaDb;Username=$numaApp;Password=$Password;SSL Mode=Disable"
        'Numa__Data__Path' = $numaExternal
        'Numa__Uploads__WorkerEnabled' = 'false'
        'Numa__Stripe__Enabled' = 'false'
        'Numa__Ai__Enabled' = 'false'
        'Logging__LogLevel__Default' = 'Warning'
    }
    # Share only the local book-to-profile mapping. The Home server opens
    # these linked sources read-only and never enables the Studio tools.
    $settingsPath = Join-Path $numaWebProject 'appsettings.Development.json'
    if (Test-Path -LiteralPath $settingsPath -PathType Leaf) {
        $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
        $links = $settings.Numa.Studio.ProfileSources
        if ($links) {
            foreach ($link in $links.PSObject.Properties) {
                if ($link.Name -match '^[A-Za-z0-9._-]+$' -and $link.Value -is [string]) {
                    $vars["Numa__Studio__ProfileSources__$($link.Name)"] = $link.Value
                }
            }
        }
    }
    # HTTP is used only for the loopback readiness check. The LAN endpoint is TLS only.
    # The DNS name selects a certificate, never a listen address. Non-SNI TV
    # clients retain the IP certificate and the same protected guest profile.
    $vars['Kestrel__Endpoints__Probes__Url'] = "http://127.0.0.1:$numaWebPort"
    $vars['Kestrel__Endpoints__Reader__Url'] = $numaUrl
    if ($trusted) {
        $vars.AllowedHosts += ';' + $trusted.Hostname
        $sni = "Kestrel__Endpoints__Reader__Sni__$($trusted.Hostname)__Certificate"
        $vars["$($sni)__Path"] = $trusted.Path
        $vars["$($sni)__Password"] = $trusted.Password
        # A wildcard entry is required for clients that omit SNI. It inherits
        # the IP certificate from Certificates:Default.
        $vars['Kestrel__Endpoints__Reader__Sni__*__Protocols'] = 'Http1AndHttp2'
    }
    $info = New-NumaProcess (Get-Command dotnet.exe).Source @($dll, '--contentRoot', $numaWebProject)
    $info.WorkingDirectory = $numaWebProject
    foreach ($key in @($info.EnvironmentVariables.Keys)) {
        if ($key -match '^(NUMA__|KESTREL__|ASPNETCORE_|DOTNET_(URLS|HOSTINGSTARTUPASSEMBLIES|FORWARDEDHEADERS_ENABLED)|OPENROUTER_|ELEVENLABS_|STRIPE_)') {
            $info.EnvironmentVariables.Remove($key)
        }
    }
    foreach ($key in $vars.Keys) { $info.EnvironmentVariables[$key] = $vars[$key] }
    return @{ Info=$info; Trusted=$trusted; Thumbprint=$thumbprint }
}

function Start-NumaHomeReader([string]$Address, [string]$Password, $Previous) {
    $slot = if ($Previous -and ([IO.File]::ReadAllText($numaWebMarker) | ConvertFrom-Json).slot -eq 'a') { 'b' } else { 'a' }
    Build-NumaReader
    $dll = Copy-NumaReaderRuntime -Slot $slot
    $launch = New-NumaHomeLaunch $dll $Address $Password
    $info = $launch.Info
    $trusted = $launch.Trusted
    $thumbprint = $launch.Thumbprint
    if ($Previous) {
        if ((Get-NumaHomeProcess).Id -ne $Previous.Id) { throw 'The home reader changed during the build.' }
        Stop-NumaHomeReader $Previous -Replacing
    }
    if (@(Get-NumaListeners $numaWebPort).Count) { throw "Another process owns port $numaWebPort." }
    $reader = Start-NumaProcess $info
    try {
        $record = @{ project=$numaRoot; process=$reader.Id; started=$reader.StartTime.ToUniversalTime().Ticks.ToString()
            sid=$numaSid.Value; url=$numaUrl; slot=$slot; address=$Address; certificate=$thumbprint }
        if ($trusted) {
            $record.hostname = $trusted.Hostname
            $record.trustedCertificate = $trusted.Thumbprint
        }
        Write-NumaWebRecord $record
        Wait-NumaHomeReady $reader $Address
        return $reader
    } catch {
        if (!$reader.HasExited) { $reader.Kill(); $reader.WaitForExit() }
        Remove-NumaWebRecord $reader.Id
        throw
    }
}

function Stop-NumaHomeReader($Process, [switch]$Replacing) {
    $record = [IO.File]::ReadAllText($numaWebMarker) | ConvertFrom-Json
    $numaUrl = $record.url
    if ((Get-NumaHomeProcess).Id -ne $Process.Id) { throw 'Home reader ownership changed.' }
    if (!$Process.HasExited) { $Process.Kill(); $Process.WaitForExit() }
    Remove-NumaWebRecord $Process.Id
    # Keep a pending code through an in-place update. A code viewer can
    # temporarily lock the file, and the replacement service still needs it.
    if (!$Replacing) { [IO.File]::Delete($pairingFile) }
    Write-Host 'Stopped the Numa home reader. PostgreSQL and the PC reader are unchanged.'
}
