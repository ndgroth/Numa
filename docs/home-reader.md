# Read Numa on a home TV

The Windows PC runs the reader and stores the library. Keep it awake and connect the TV to the same trusted private network. The ordinary PC reader and Book Studio can stay open.

## Connect with TV Bro

1. Double-click [Numa-TV.cmd](../scripts/Numa-TV.cmd) on the PC. On first start it builds the reader. It shows the address and an eight-digit code. Closing this window leaves the reader running.
2. Open TV Bro on the TV. Type the first address shown, including `https://`, `:5443` and `/tv`. Bookmark the hostname when configured. If it times out, check the firewall section below.
3. A [trusted hostname](#trusted-hostname) should open without a certificate warning. Stop if the browser warns for that hostname. The original numeric address uses a self-signed certificate and will still warn. Keep the existing browser data for guest readings saved at that address. Leave browser security enabled and use the trusted hostname for account passwords.
4. On **Connect this TV**, enter the code and choose **Open Numa**. The code works once for 90 minutes. Reopen the launcher to issue another. A paired browser keeps access for up to 90 days. Use a regular tab with cookies enabled.
5. If the arrows move a pointer, hold **OK** and choose the directional pad in TV Bro’s [Direct navigation mode](https://github.com/truefedex/tv-bro/releases/tag/v2.1.4). Press an arrow to focus a control, then **OK** to activate it. While reading, **Left / Right** turn pages, **Up** reaches the menu and **Down** shows decisions. If Back switches to the pointer, use the on-screen Close control.

Use the latest TV Bro and Android System WebView for native menus. In Direct navigation mode, press **Back** to return to the cursor. Move it with the arrows and select with **OK**. You can adjust **Cursor speed** in TV Bro.

## Picture and sound

The TV layout scales the bookshelf, menus and text together. Use **Aa** to fine-tune the story text. TV mode remembers the setting on this device.

When the reader has a [browsing soundtrack](../README.md#browsing-music), **Music** switches it on or off. Home and Shop teasers start silent. Select the speaker to hear a banner alongside the music. Muting either leaves the other playing. The browsing theme stays off during book intros and reading.

Without a browsing track, each new TV teaser starts with sound when the browser permits it. The speaker mutes just the current teaser. If **Select for sound** appears, select the speaker once. The two players used for the crossfade keep that permission through the rotation. A reload can require a new press. To permit playback before the first press, TV Bro offers [Autoplay media](https://github.com/truefedex/tv-bro/blob/v3.2.0/app/src/main/res/values/strings.xml#L601-L602) (in French, **Lecture automatique des médias**). This setting also affects other sites.

Reading starts with ambience and sound effects at 65% on a new TV profile. Where the story permits it, quiet room tone continues between effects. Authored silence stays silent. The speaker controls reading sound separately from the banner. Existing mute choices and levels are preserved. Use **Reset levels** in the speaker panel to restore the TV levels. Select **Aa → Background audio → Sound effects only** to keep music off.

Use the headphones for **Read aloud** when you want narration. If the TV lacks a reading voice, choose **Listening options → Device → Prepare locally**. The installed local voice pack on the PC can supply narration. The home launcher leaves paid generation and checkout disabled.

## Reader profiles

After pairing, **Who’s reading?** appears under the Numa logo. Select **Add profile** on the device where you want to keep an existing anonymous reading. Choose a username or email, a password of at least 12 characters and your country. A new account inherits this browser’s previous guest readings. Signing in to an existing account preserves its own history.

On the other device, select **Sign in** and enter those same credentials once. Use your saved tile on subsequent visits. The selection applies across the library, readings and My uploads. A browser can remember up to five profiles for 90 days using protected cookies. Anyone with access to the browser can open those profiles. Numa stores no password in the profile list. Administrator accounts cannot be added to the list.

Use **Profile → Switch profile** to change readers and **Manage profiles** to forget a profile on this browser. Signing out forgets the current profile. Neither action deletes the account. Clearing browser data also clears device pairing.

## Trusted hostname

Use a dedicated DNS name you control, for example `tv.example.com`. It must resolve to the PC’s private IPv4 address on the TV’s network. A public A record discloses the private address and some routers filter these answers. A local DNS record also works. Keep the PC’s address stable, such as with a DHCP reservation. The hostname will appear in public certificate logs. Keep router port forwarding off.

Run the [certificate script](../scripts/Set-TVCertificate.ps1) from the Numa folder in a fresh PowerShell 7.4 or newer process. It saves Posh-ACME and the account under the user-private `local\home\acme` directory. Only use `-AcceptLetsEncryptTerms` on first registration after accepting the [Let's Encrypt subscriber agreement](https://letsencrypt.org/repository/). Substitute the real hostname for the example below.

```powershell
pwsh -NoProfile -File scripts/Set-TVCertificate.ps1 -DnsName tv.example.com -AcceptLetsEncryptTerms
```

Add the displayed TXT value at `_acme-challenge.tv` in the `example.com` zone. Wait until it is visible in DNS. Run the following to validate the order, verify the certificate chain and reload the reader. Remove only that challenge value after successful validation.

```powershell
pwsh -NoProfile -File scripts/Set-TVCertificate.ps1 -DnsName tv.example.com -Complete
pwsh -NoProfile -File scripts/Start-TV.ps1 -Restart
```

The new hostname needs one fresh pairing because cookies are scoped to the address. On the original IP bookmark, open **Home → Open trusted TV address** to avoid typing the hostname on a remote. The IP pairing page offers the same shortcut. Bookmark the new page in TV Bro and enter the current code there. If a search engine appears, use the browser’s own address bar. Only enter the pairing code on Numa’s **Connect this TV** screen.

The original IP bookmark still works. The trusted hostname has separate browser storage, so earlier anonymous readings from the IP address do not transfer to it automatically. The reader chooses the certificate using TLS Server Name Indication and continues listening on the private IP and loopback only.

**Renewal is manual.** No DNS API credentials are stored. Check the renewal date by running the certificate script with just `-DnsName tv.example.com`. When due, use `-Renew` to prepare a new order, publish its new TXT value, then repeat the completion and restart steps above. Certificate renewal for the same hostname preserves pairing as long as the IP certificate and Windows account remain unchanged.

```powershell
pwsh -NoProfile -File scripts/Set-TVCertificate.ps1 -DnsName tv.example.com -Renew
```

## Windows network access

The launcher binds to one private IPv4 address with a default gateway. PostgreSQL stays on the PC. A separate HTTP listener on loopback serves health probes only. The reader rejects unpaired access to the library, media and interactive sessions. It does not configure the router or start at Windows sign-in.

For the first connection, run the following in an administrator PowerShell window from the Numa folder while the home reader is running. The [firewall helper](../scripts/Set-TVFirewall.ps1) permits the .NET host on TCP 5443 only on that private interface and its subnet. Reapply it if the address changes. Third-party firewall software may need a matching allowance. Keep port forwarding off.

```powershell
$reader = Get-Content -Raw -LiteralPath .\local\home\reader-process.json | ConvertFrom-Json
.\scripts\Set-TVFirewall.ps1 -Address $reader.address
```

To remove that rule, run `.\scripts\Set-TVFirewall.ps1 -Remove` in the same administrator window. All other commands run as the normal PC user.

## Manage the reader

| Action | PowerShell command |
| --- | --- |
| Start the reader or issue a new code | `.\scripts\Start-TV.ps1 -Pair` |
| Verify the process, listener and readiness | `.\scripts\Start-TV.ps1 -Status` |
| Rebuild after code changes or an address change | `.\scripts\Start-TV.ps1 -Restart` |
| Choose one of several private connections | `.\scripts\Start-TV.ps1 -Address <PC IPv4 address> -Restart` |
| Stop just the TV service | `.\scripts\Start-TV.ps1 -Stop` |

After a PC restart, reopen Numa-TV.cmd. A change to the PC’s private address or its self-signed IP certificate requires pairing again. Update the DNS address and firewall rule if the IP changes. To revoke all device sessions, stop the TV service and remove just `local\home\tv.pfx` before restarting. Use **Manage profiles** to remove individual saved logins from the TV. Keep the files in `local\home` and `local\credentials` private.

The normal PC launcher still follows the lifetime of its browser tabs. Stop the TV service first if you need to shut down PostgreSQL. `Stop-Local.ps1 -ReaderOnly` leaves the home reader and database running.
