# Production readiness

Use the [integration audit, rehearsal and evidence assessment](reading-service.md#release-assessment) before reviewing the deployment steps below. The automated gate distinguishes an absent measurement from a verified zero. Its thresholds are proposed defaults for evaluating a paid service.

See [recovering from interruptions](reading-recovery.md#batch-4--catalogue-and-session-availability) for the catalogue metrics, session behavior and the checks for a stale or draining host. Preserve the waiting page and `Retry-After` header if the gateway forwards a reader page’s 503 response.

Keep public sales disabled until the intended host passes the configuration check, traffic rehearsal, backup restore and payment rehearsal below. Record the build identifier, environment, measured results, exceptions and person responsible for each decision. Never attach credentials, customer records or full request URLs to that record.

## Build and configuration

Run the checks from the workspace with the dedicated Numa development database and external test data. The [release gate](release-gate.md) uses disposable records and simulated payment and provider results. Run the scripts sequentially because they share isolated build output.

```powershell
& ./scripts/Test-Isolated.ps1 -Configuration Release
& ./scripts/Test-Release.ps1
dotnet publish src/Numa.Web/Numa.Web.csproj -c Release -warnaserror
& ./scripts/Test-Isolated.ps1 -Configuration Release -CheckArguments @('--smoke-published')
```

The smoke check starts a separate Staging process from the standard Release publish directory, uses the launcher-owned local PostgreSQL database and closes that process after testing. It checks the session cookie, probes, 120 requests with up to 12 in flight, disabled payments and request throttling. It does not open interactive circuits. For a focused rerun of deployment, access and checkout checks including signed test events, use `& ./scripts/Test-Isolated.ps1 -Configuration Release -CheckArguments @('--launch-checks','--postgres')`.

Deploy the reader publish output separately from Studio, developer tooling and book packages. Run the following in the published reader directory under the proposed service identity and configuration. Omit `--sales` for a reading-only deployment and `--replicas` for one instance.

```powershell
dotnet Numa.Web.dll --check-deployment --replicas --sales
```

Exit 0 means the static settings passed. Exit 1 lists configuration problems. Exit 2 indicates incorrect arguments. This check never starts a server, opens PostgreSQL, validates credentials or contacts Stripe. Production startup also checks the configured features. Set `Numa__Hosting__Replicated=true` on every replica to enforce replicated settings on ordinary startup.

| Setting | Required evidence |
| --- | --- |
| `DOTNET_ENVIRONMENT=Production` | Use the production host settings on the deployed reader. Keep Development private. |
| `AllowedHosts` | List exact public host names separated by semicolons. Use an allowed Host header on probes. |
| `Numa__Hosting__KnownProxies__0`, `__1`, … | For proxy TLS termination, list each immediate proxy IP. Have the proxy strip incoming forwarding headers, preserve Host and supply matching X-Forwarded-For and X-Forwarded-Proto values. Numa accepts one hop. Disable automatic forwarded headers. Direct listeners need HTTPS. [ASP.NET Core proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-11.0) |
| `Numa__Database__ConnectionString` | Inject the secret for `numa_reader_prod`, role `numa_reader_app`, schema `numa_reader`. Require `SSL Mode=VerifyFull` for remote hosts, trusted roots and pooling with at least two connections. Disable parameter logging and detailed database errors. Verify [Numa database permissions](postgres.md) and [Npgsql TLS](https://www.npgsql.org/doc/security.html). |
| `Numa__ReaderCookieApplication`, `Numa__Hosting__KeyRingPath`, `Numa__Hosting__KeyCertificateThumbprint` | Use one stable application name per environment and a durable shared directory outside the application. Restrict its permissions to the intended service. All replicas need access to the certificate and private key. Keep previous decryption keys available during rotation. Check a session and a media ticket across real hosts after restart. [ASP.NET Core data protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-11.0) |
| `Numa__Uploads__WorkerEnabled`, `Numa__Uploads__Path`, `Numa__Data__Path` | Disable upload workers on reader-only instances. Provision a separate worker or designated reader with uploads enabled. Give recovering workers the same durable external checkpoint location. Keep private files outside the public directory and separate from editorial content. |

To bootstrap an administrator outside Development, pipe a single generated password of 12 to 128 characters from the service secret manager to `dotnet Numa.Web.dll --create-administrator <operator-email>`. Close standard input after the password. The command refuses an existing address. Keep the password out of command arguments, process logs and files in the release directory. Development retains its separate local credentials workflow.

## Traffic and recovery

- Configure the gateway for WebSockets and session affinity for interactive server circuits. Shared data protection allows a fresh connection to use the same credentials. A running circuit retains state on its host. Check that a disconnected reader can reopen the last committed turn on another host. [Blazor server hosting](https://learn.microsoft.com/en-us/aspnet/core/blazor/host-and-deploy/server/?view=aspnetcore-11.0)
- Probe `GET` or `HEAD` on `/health/live` and `/health/ready`. Both are empty, uncached responses. Liveness remains 200 during initialization and becomes 503 on terminal startup failure. Readiness is 503 until startup completes, while shutting down and at 45 seconds since the last successful catalogue check. A successful poll restores it. Polls normally run every 15 seconds. The probes add no database traffic. Check that database downtime removes replicas from service without triggering a restart loop.
- Restrict direct access to the backend. Apply shared request and connection limits at the gateway. The built-in IP limits apply per process. Avoid logging query strings or media tickets at the gateway. Record request errors, rejected requests, active and disconnected circuits, query latency, reserved connections, worker backlog, provider costs, outstanding orders, webhook failures and catalogue refresh failures. Assign an alert owner.
- Budget maximum PostgreSQL connections across all simultaneous instances, including a rolling replacement, upload workers and administrative headroom. The reader reserves up to half of each pool for operations that hold a lock while making additional queries. Validate peak memory during catalogue replacement. Each replica still keeps the loaded editions in memory, and a refresh can temporarily hold two catalogues.
- Agree on peak simultaneous circuits, turn rate, latency percentiles, error limit, recovery time and tolerated data loss. Replay a realistic distribution of short and long readings, portraits, sound, reconnects and purchases through the intended gateway. Exercise a replica drain, a cold replacement, a catalogue update and a database interruption. Verify duplicate submissions and customer isolation after recovery. Keep a record of sustained and burst results.
- Take a coordinated backup and restore it to a separate, dedicated Numa recovery environment. Check accounts, book files, journals, checkout orders, entitlements, credit balances and key recovery. Follow [rollback procedures](release-gate.md#deployment-and-rollback). Reconcile payments received since the backup before reopening writes.

### Reproduce the local database profile

```powershell
& ./scripts/Test-Isolated.ps1 -Configuration Release -CheckArguments @('--profile-readers','64','25')
```

Choose 1–64 readers and 1–50 turns each. Two store instances each use a pool of six connections against the launcher-owned loopback database. Every turn is retried on the other instance using the same submission ID. The test verifies ownership, matching history, choices and revision, then reloads each reading and removes its fixture. Timing excludes setup and cleanup. The throughput includes retries and final reloads.

A local Release sample on 20 December 2026 completed 1,600 commits and 1,600 retries in 6.296 seconds, or 254.14 commits per second. Turn latency was 94.83 ms at p50, 412.66 ms at p95 and 1,088.68 ms at p99. The workload uses the independent station fixture, short wait actions, one process, two pools and no online providers. Browser rendering, Blazor circuits, network round trips to remote services and real payments require separate measurements.

## Sales rehearsal

1. Confirm rights to distribute each book and its assets. Obtain decisions on territories, prices, taxes, receipts, customer support, privacy, account recovery, refunds, disputes and access after book refunds. Numa currently applies credit reversals automatically. Book refund and entitlement decisions require operator review.
2. In a private Development environment use Stripe test credentials with a Numa development or test database. Set `Numa__Stripe__PublicBaseUrl` to the checkout origin. Set `Numa__Stripe__WebhookSecret` for the matching endpoint at `/payments/stripe-webhook`. Keep live credentials out of this environment. Verify Connect seller onboarding and payouts, a Numa book and an approved author upload. Check the exact amount, currency, destination and split on each Stripe payment.
3. Subscribe to `checkout.session.completed`, `checkout.session.expired`, `checkout.session.async_payment_succeeded` and `checkout.session.async_payment_failed`. Include `charge.refunded` and `charge.dispute.created` for credits. Use the platform endpoint and preserve the signed raw request body. Test successful delivery without a browser return, delayed confirmation, repeated and out-of-order events, cancellation, stale prices and concurrent returns. Check one purchase and one entitlement or credit grant. [Stripe fulfilment](https://docs.stripe.com/checkout/fulfillment) and [webhook delivery](https://docs.stripe.com/webhooks)
4. Reconcile unresolved orders with Stripe using the stored session or the order ID in compact UUID format as the client reference. A pending order missing its session for 23 hours stops automatic creation retries. Investigate before offering another purchase. Never mark an order paid based on a redirect. Review this queue with a restricted read-only operator account.

```sql
SELECT id, created, amount_cents, currency, ai_credit_pack, session_id IS NULL AS missing_session
FROM numa_reader.checkout_orders
WHERE status = 'pending' AND created < now() - interval '23 hours'
ORDER BY created
LIMIT 100;
```

5. For approved live operation inject `Numa__Stripe__SecretKey`, the production endpoint secret and an HTTPS public origin with an allowed host. Set `Numa__Stripe__Enabled=true` only on the approved rollout. Credit packs require the additional `Numa__Credits__AllowLivePayments=true` opt-in. Confirm provider unit costs and the EUR conversion setting first. Production configuration checks validate shape and mode. Verify actual account permissions, delivery and reconciliation with an authorized controlled transaction before broad traffic.
6. If sales fail, block **new checkout requests** at the gateway and keep signed webhook delivery available for in-flight orders. Disabling the entire Stripe integration also stops the webhook handler. Reconcile pending payments and inspect grants before resuming checkout.
