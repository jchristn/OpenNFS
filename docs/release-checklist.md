# OpenNFS Release Checklist

Use this checklist before any branch claims that a protocol version or security mode is supported.

## Core repository gates

- `dotnet build src/OpenNFS.sln -c Release -m:1` passes with no warnings promoted to errors and no failed projects.
- `pwsh ./scripts/Generate-Xdr.ps1 -Check` passes with no generator drift.
- `dotnet run --project src/Test.Automated/Test.Automated.csproj -c Release --no-build --framework <tfm> -- --results artifacts/touchstone-results-<tfm>.json` passes on both `net8.0` and `net10.0` (the runner multi-targets, so `--framework` is required), including `MountSessionSuites` and the Docker-backed `InteropMountSessionSuites`. Do not set `OPENNFS_SKIP_DOCKER` for this gate; CI sets it on its net8.0 step only, because the net10.0 step and the AOT job run the Docker cases there.
- The framework hosts `Test.Xunit3` and `Test.Nunit` build as part of the solution build. They run the same `Test.Shared` descriptors as `Test.Automated` for IDE test explorers; `dotnet test src/Test.Xunit3` and `dotnet test src/Test.Nunit` are optional local runs, not release gates.
- The `Tests` GitHub Actions workflow (`.github/workflows/tests.yaml`) is green for the release commit.
- `pwsh ./scripts/release/Assert-NoSkippedTests.ps1` passes on the release branch.
- `pwsh ./scripts/release/Assert-ReleaseChecklist.ps1` passes on this file.
- `pwsh ./scripts/release/Assert-RepositoryHonesty.ps1` passes on the release branch.

## Package and sample gates

- The package version in `src/Directory.Build.props` matches the `CHANGELOG.md` heading being released (currently `0.4.0`), with no prerelease suffix; the README and CHANGELOG say the libraries are alpha.
- `dotnet pack` of both public packages into `artifacts/nuget-<version>` produces a `.nupkg` and `.snupkg` per package whose nuspec carries the `MIT` license expression, `README.md`, and the `https://github.com/jchristn/OpenNFS` repository URL, and whose `lib/` folders carry the bundled internal assemblies with XML docs (PDBs in the `.snupkg`).
- A clean console app outside the repository restores both packages from that folder and runs an in-process `OpenNfsServerApplication` plus the mounted-session client APIs.
- `dotnet pack src/OpenNFS.Server/OpenNFS.Server.csproj -c Release` produces `.nupkg` and `.snupkg`.
- `dotnet pack src/OpenNFS.Client/OpenNFS.Client.csproj -c Release` produces `.nupkg` and `.snupkg`.
- Clean external package-consumer validation continues to pass for both public packages.
- Clean external `OpenNFS.Server` validation continues to include Linux kernel mount, browse, and transfer coverage.
- Clean external `OpenNFS.Client` validation continues to include the sample server, `knfsd`, and `nfs-ganesha`.
- `Sample.OpenNfsServer` starts from the documented config path and serves the documented defaults without manual patching.

## NFSv3 plus MOUNT v3 support gates

- Linux mount and transfer validation against the sample server passes.
- Linux mount and transfer validation against the public packaged server path passes.
- Required `pjdfstest` subsets for the claimed NFSv3 surface pass.
- Required Connectathon subsets for mounted filesystem semantics and v3 locking pass.
- `pwsh ./scripts/release/Assert-ConformanceArtifacts.ps1 -ResultsDirectory artifacts` passes against fresh, non-synthetic conformance manifests.
- The current `knfsd` and userspace Linux peer matrix continues to pass browse, transfer, and negative-path coverage.

## NFSv4.0 support gates

- The direct-peer `OpenNFS.Client -> OpenNFS.Server` and `OpenNFS.Client -> Sample.OpenNfsServer` suites pass for the claimed NFSv4.0 surface.
- The direct-peer `OpenNFS.Client -> nfs-ganesha` matrix passes for the claimed NFSv4.0 surface.
- The direct-peer `OpenNFS.Client -> knfsd` matrix passes for the claimed NFSv4.0 surface.
- Required `pynfs` suites for the claimed NFSv4.0 surface pass, including negative-path coverage.

## NFSv4.1 support gates

- The direct-peer NFSv4.1 session matrix passes for the claimed `OpenNFS.Client` surface.
- Required `pynfs` suites for the claimed NFSv4.1 surface pass, including session-management and negative-path coverage.

## Delegation gates

- `Compliance-NFSv4-0.Callback.*`, `Compliance-NFSv4-1.Deleg.*` and `Compliance-NFSv4-2.Deleg.*` pass, including the two-instance and NFSv4.0-with-NFSv4.1 cases.
- The `pynfs` delegation runs (`PynfsNfs40DelegationsAgainstOpenNfs`, `PynfsNfs41DelegationsAgainstOpenNfs`, `PynfsMinorVersion2DelegationsAgainstOpenNfs`) match `scripts/interop/pynfs/nfs4x-deleg-expected-failures.txt` exactly.
- `DelegationSuites.LinuxKernelClientsReadDelegationRecalledByWrite` passes: a Linux mount by a second kernel client recalls the first client's read delegation.
- Delegations stay off by default, and `docs/delegations.md` matches `NfsDelegationSettings` (defaults and ranges).

## Security-mode gates

- No security mode is described as supported until its peer matrix and conformance suites pass.
- `RPCSEC_GSS` with `krb5`, `krb5i` and `krb5p` is claimed for the system-GSSAPI mechanism (`OpenNfsKerberosMechanism`, integrity and privacy on net10.0) and for the managed acceptor (`UseManagedKerberos`, both frameworks). The claim holds only while the Kerberos sample path, the client probe, the CI KDC scenario, the `Compliance-RPCSEC-GSS.Kerberos*` cases, `KerberosAcceptorSuites` and the two-realm Linux kernel Docker case all pass.
- Sample Kerberos setup steps in `README.md` and `docs/hardening-gss.md` are sufficient to run the documented scenario without manual guesswork, for one realm (`--kerberos-keytab`) and for several (`--kerberos-managed-keytab` once per realm).

## Documentation and honesty gates

- `README.md` and `CHANGELOG.md` describe only the versions and security modes that passed the required gates.
- pNFS is a permanent non-goal for OpenNFS; no layout protocols, no data-server flows, no advertisement. RDMA remains out of scope for the current release line and may be evaluated as a separate feature line in a later phase.
- No placeholder implementation, placeholder test gate, or skipped conformance requirement remains for any claimed feature.

## Sign-off

- Archive the final `touchstone-results.json`, package outputs, Linux mount logs, and conformance logs for the release candidate.
- Record the exact peer matrix used for the support claim, including sample server, `knfsd`, and `nfs-ganesha` where applicable.
- Do not merge a support claim until every applicable gate above is checked off with evidence.
