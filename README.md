# Link Shortener

CLC's link shortening and one-time note service.

## Creating links

Sign in to [Link Shortener](https://go.clcohio.org/) and drag **Shorten Link** to your bookmarks bar. Select that bookmark while viewing a page to open the authenticated creation form in a new tab with the page address filled in. Review the destination, optionally enter a custom short identifier, and select **Create Short URL**.

You can also type a destination directly. The create and edit forms accept HTTP and HTTPS URLs and add `http://` to addresses such as `example.com/page`.

## Managed releases

[Contract 4](.clc/release.json) selects the conventional producer from the Clc.Deployment beta.27 toolkit. The toolkit supports the existing exact `Clc.Deployment.AspNetCore` beta.25 reference without changing either lock. The [tag workflow](.github/workflows/release.yml) builds a framework-dependent win-x64 application with SDK 10.0.405, restores both locked graphs, runs the test project and packages the qualified publish. An authorized operator pushes an unused protected tag on the reviewed commit. Deployment uses the exact archive published to the immutable GitHub Release.

| Example tag | Destination | ASP.NET Core environment |
| --- | --- | --- |
| `v1.2.3-dev.1` | `link-shortener-dev` | Production |
| `v1.2.3` | `link-shortener-production` from protected `master` history | Production |
| `v1.2.3-beta.1` or `v1.2.3-rc.1` | Artifact only | No deployment |

Before enabling releases, follow the pinned [GitHub setup](https://github.com/clcdpc/clc-deployment/blob/ca6497abc793202513bf2df95e7b8b0b331ebaa1/docs/github-setup.md). Protect `master` and release tags, restrict release actors, enable immutable releases and allow the pinned workflows. Verify selected repository access to `clc-deployment-dev` and `clc-deployment-production`. Commissioning and deployment select these organization groups by channel. Each server has one shared Windows x64 runner with default labels. Keep PR and general CI work on hosted runners and verify active all-workflow actor restrictions. Select branch `master` for commissioning in both environments and tag `v*.*.*-dev.*` for DEV or `v*.*.*` for Production. The toolkit checks the exact tag and channel. Set `CLC_RUNTIME_ACCOUNT` and `CLC_HOSTNAME` only in each environment. Keep the approved account. Use a nonempty advanced `CLC_HTTPS_BINDINGS` array or dispatch override only with hostname mode unset. Remove repository and organization definitions. Enter pool credentials locally in IIS.

## Windows hosting

Obtain ThreatLocker approval for the x64 .NET 10 Hosting Bundle, runner tools and execution from `%ProgramData%\clc\link-shortener\Application`. Follow the [host prerequisites](https://github.com/clcdpc/clc-deployment/blob/ca6497abc793202513bf2df95e7b8b0b331ebaa1/docs/setup-guide.md) for Windows Server 2022, PowerShell, IIS, Application Initialization and in-process ANCM V2. Use a dedicated site with one root application and its own x64 Integrated pool. Check Anonymous Authentication, AlwaysRunning, preload, **Load User Profile**, the approved SpecificUser account and its logon rights. Verify the local HTTPS binding, hostname, trusted certificate and private key.

Administrators own permissions, including inherited grants. Check effective access for the pool account and keep the deployment identity separate. Preserve existing owners, inherited and explicit grants and denies. Keep secure provisioning. Add only directory traversal and metadata access on `clc` and this root, plus the minimum rights below. Keep siblings isolated and refer excessive grants to an administrator. Use `dotnet Clc.LinkShortener.dll --clc-appdata-directory` from a staged publish to confirm the OS-resolved root before configuration loads.

| Under `%ProgramData%\clc\link-shortener\` | Contents | Pool access |
| --- | --- | --- |
| `Application\` | Replaceable publish including `config\example.json` | Read and Execute |
| `Config\` | Authoritative `application.json` including the Entra credential | Read |
| `Keys\` | Persistent Data Protection key ring | Modify |
| `Logs\` | Daily application logs and writer lock | Modify |
| `Deployment\` and `Inbox\` (when present) | Protected records, backups and deployment working files | None |

### Convert settings and preserve state

- Confirm the active physical site, working directory, old pool settings, adjacent `appsettings.json` identity override and any archived or underscore-style roots. The old standard location was `%ProgramData%\clc-link-shortener`. For Clc.Configuration beta.6, carry the selected `Config\application.json` into `%ProgramData%\clc\link-shortener\Config\application.json`. Copy effective values by the same keys. Missing files now fail closed. For a new installation, explicitly copy the [sanitized example](src/config/example.json) and replace every marker before startup.
- For older `C:\web\shorturl` installations using the legacy loader, merge `appsettings.json`, `appsettings.<environment>.json`, `config\settings.json`, `config\settings.<environment>.json` and effective process environment (including IIS and `web.config`) in that order. Use the old environment. Expand `__` paths into nested JSON, preserve array indices and compare the result privately. Retire the old overrides after verification.
- Preserve `Clc:ApplicationName` (membership value `link-shortener`), `Clc:DatabaseServer` or, when blank, its `Clc:Database:Hostname` fallback. Copy `AzureAd` with the actual credential mechanism, tenant, app registration and HTTPS callback (normally `/signin-oidc`). Preserve `AllowedHosts` including the probe hostname and any listener controls. Keep existing `Cloudflare` settings, or explicitly [map old ClientIp trust settings](sql/README.md#3-configure-the-proxy-and-deploy-the-application) after verifying immediate peers. Never infer forwarding from headers alone.
- Clc.Configuration beta.8 reads once, replaces ambient application providers and retains host listener controls. Restart to reload. A deployment-local `ClcConfiguration:ApplicationDirectoryName` beside the binaries changes the final root segment under `clc` for configuration, logs and keys. Leave it absent in managed IIS. The staged validator checks that discovery agrees with the explicit file, reads that file and validates required settings and Cloudflare options without starting the host, opening SQL or touching keys.
- Preserve `Logging:LogLevel`, `Logging:File:Enabled` and `RetentionDays`. Remove `Logging:File:MaxFileSizeBytes` and `MaxArchiveFiles`. Switch collectors from `Logs\clc-link-shortener-yyyy-MM-dd.log` and archives to `Logs\yyyy-MM-dd.log` plus stderr. Archive historical logs separately without importing them into active retention. See [collector and privacy checks](sql/README.md#4-verify-after-deployment).

**Before cutover**, have the DBA run the [note schema preflight and verify cleanup](sql/README.md) on the intended database. Resolve failures before deployment. Verify immediate proxy peers and forwarding. The pool needs integrated SQL access to read membership `UsersInRoles` and `EmailDomains`, select/insert/update `LinkShortener.dbo.Links`, insert `dbo.LinkVisits` and both note audit tables, and select/insert/delete `dbo.Notes`. The deployment does not provision SQL.

## Commissioning and existing-host migration

Dispatch [Initialize Deployment Host](.github/workflows/initialize-deployment.yml) from protected `master` for the intended target. Inspect the server and the plan before making changes.

- **Flat DEVWEB** — Freeze retries and resolve interrupted attempts under the old revision. Stop the site and pool, confirm worker exit and back up IIS, credentials and profile, certificates, permissions, all deployment files, external configuration, logs, keys and SQL. Verify the backup. If only initialized, archive the old resources outside active paths after approval. The flat root blocks fresh provisioning. For valuable managed history use the [same-ID move](https://github.com/clcdpc/clc-deployment/blob/ca6497abc793202513bf2df95e7b8b0b331ebaa1/docs/programdata-migration.md) with an independent copy and Preview before Apply. Preserve receipts. Roll back the move only before new writes, then repair forward. Never run flat binaries against the moved namespace.
- **Fresh host** — Use `link-shortener` for a dedicated site and pool and require an unused namespace. Run **Preview**, then **Initialize** with adoption off. Set credentials, external configuration and permissions with automatic startup disabled. Keep a new Keys directory empty only for a genuinely new installation. Restore any existing ring before startup.
- **TLS** — Review hostname-specific HTTP 80 and SNI HTTPS 443. The toolkit selects an eligible certificate or defers assignment. An administrator may manually start the site for win-acme if necessary. Stop site and pool again, confirm worker exit and use Preview before **ConfigureHttps** on an undeployed stopped target to complete the pair or assign an installed certificate. Retain HTTP. Arrange renewal externally.
- **Legacy path** — A site still at `C:\web\shorturl` needs a manual path change before adoption. In an exclusive window, record the IIS configuration, bindings, identity, profile, ACLs and environment, and retain the old files and key store. Stage the ProgramData directories and migrate effective settings from legacy `config/settings.json`, appsettings and environment overrides into the external JSON. Stop the site and pool, confirm worker exit, remove migrated overrides and point the existing root at `%ProgramData%\clc\link-shortener\Application`. Leave the pool and site stopped with automatic startup disabled and zero workers, then follow the adoption steps below. Do not copy legacy settings into `Application`.
- **Existing dedicated site at the managed path** — Preserve any installed binaries, bindings, certificates, pool identity, profile, external data and ACLs. Verify the exact physical path, dedicated resources and account above, no overlapping IIS content roots, isolated persistent directories and empty or absent `Deployment`. Check for active jobs, locks and pending recovery. Resolve conflicts with the administrator. Select **Adopt existing** for both **Preview** and **Initialize**, supply actual site and pool names if different from `link-shortener` and leave the binding override empty. Expect `Adopted` and new `Deployment\host.json` and `state.json`. Adoption records existing resources. It does not repoint IIS or repair permissions. For matching managed records skip initialization.

Preserve the entire `%ProgramData%\clc-link-shortener\Keys` ring including every `key-*.xml` and revocation file, or its actual overridden equivalent. Restore it intact under the new `Keys` directory. Never overwrite a different ring. Preserve the `clc-link-shortener` discriminator, Windows host, pool identity, SID, loaded user profile and user-scoped DPAPI material. The code uses `protectToLocalMachine: false`. A legacy installation using framework-selected keys and a path-based discriminator may require fresh sign-in and reloading forms on its first transition. Retain that original profile and store for rollback.

Run **Validate** with adoption off and overrides cleared. Require `ReadyForFirstDeployment` or `ReadyForDeployment` before authorizing the tag. Validation cannot establish application startup or dependency access.

## DEV acceptance and rollback

Qualify DEV before Production. Check the receipt in `Deployment\state.json` against the tag, source commit, archive digest and run. Anonymous HTTPS `GET /health/ready` must return 200, `no-store` and contract 2 with `ready`, `link-shortener`, the expected release ID and commit, and `Production`. The probe checks startup and identity only. Ordinary local builds return 503.

Check the client-facing certificate and Entra sign-in, bookmarklet, authenticated create/edit, denied edits and a known anonymous redirect. Complete the [note, proxy, audit, logging and recycle checks](sql/README.md#4-verify-after-deployment) with disposable data. Verify automatic startup, retained keys, a surviving session and a still-valid open form after recycle. Keep secrets, cookies, claims, note text and share URLs out of evidence.

- For preparation failure, correct the cause and retry the failed deployment job. After interrupted replacement or failed readiness, confirm IIS is stopped, preserve the state, attempt and backup, and follow [managed recovery](https://github.com/clcdpc/clc-deployment/blob/ca6497abc793202513bf2df95e7b8b0b331ebaa1/docs/deployment.md). Use the pinned `Restore-ClcIisDeployment` for the unresolved attempt or an authorized repair forward. First-install restore without a prior receipt leaves IIS stopped. To revert an accepted release, qualify the known-good code under a newer version.
- For legacy fallback, reconcile pending recovery first. With the site and pool stopped, restore the recorded `C:\web\shorturl` path, settings, environment and profile. Restart and verify sign-in and a known redirect. Retain ProgramData for retry and restore the managed path before validating again. Binary rollback cannot undo visits or recover consumed notes.

## Link administration

`Clc.Authentication` signs users in through Microsoft Entra and looks up their CLC organization by username domain. The application checks the `Admin` role claim to allow listing and editing all short links. Manage that role in `clc_web_membership.dbo.UsersInRoles` with `RoleName` set to `Admin`, the signed-in `Username`, and the configured `ApplicationName`.

## PR validation

[PR validation](.github/workflows/pr-validation.yml) exercises an ordinary Release build, synthetic readiness and publish exclusions. It seeds synthetic operational files in a clean checkout and compares the published example byte-for-byte. [Verify deployment integration](.github/workflows/verify-deployment.yml) checks all four routes and qualifies a DEV package on PRs. Manual dispatch qualifies all four packages. For local `Test-ClcApplicationIntegration.ps1 -Full` and intentional lock updates use the [pinned consumer instructions](https://github.com/clcdpc/clc-deployment/blob/ca6497abc793202513bf2df95e7b8b0b331ebaa1/docs/shared-release-orchestration.md) with both project paths from `.clc/release.json`. Check that the archive contains only the unchanged example under `application/config/`.

SQL integration tests skip unless `LINK_SHORTENER_TEST_SQL` points to a [disposable SQL Server](sql/README.md#local-verification). Qualify separately before release. Agent job verification and live DEV acceptance are separate checks.

The test hosts create configuration, logs and keys in unique temporary directories. For an interactive development run, build Debug and place the package's local identity override beside `src/bin/Debug/net10.0/Clc.LinkShortener.dll` in an `appsettings.json` containing `{"ClcConfiguration":{"ApplicationDirectoryName":"link-shortener-local"}}`. Run `dotnet run --project src --no-build -- --clc-appdata-directory` to confirm the separate root, then provision development settings there. Keep this build-local override out of Release artifacts.
