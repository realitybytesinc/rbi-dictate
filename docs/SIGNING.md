# Code signing

Every build of `main` and every release signs `rbi-dictate.exe` (plus the app's own DLLs) and
`rbi-dictate-setup.exe` with RBI's public-trust certificate, **CN=Reality Bytes Incorporated**, using
Azure Artifact Signing (formerly Trusted Signing) through
[azure/artifact-signing-action](https://github.com/Azure/artifact-signing-action).
Pull requests are never signed. The **Check signatures** step fails the build if either file isn't validly signed.

## How it's set up

There are no passwords or client secrets. GitHub proves who it is to Azure with OIDC (a short-lived token
GitHub issues to each workflow run), and Azure only accepts tokens from this repo's `signing` environment.

| Piece | Value |
|---|---|
| Entra tenant | `fc6386e2-355e-4759-aa03-8cd563c26897` |
| App registration | `github-rbi-dictate-signing`, app ID `bd8f1462-83b2-4803-b694-20b459e2d0b5` |
| Federated credential | issuer `https://token.actions.githubusercontent.com`, subject `repo:realitybytesinc@165125466/rbi-dictate@1481558421:environment:signing` (the org uses immutable-ID subjects: owner and repo IDs, so a renamed or re-created repo doesn't inherit access) |
| Signing account | `rbi-codesigning` (resource group `codesigning`, West US 2), endpoint `https://wus2.codesigning.azure.net/` |
| Certificate profile | `WarpRMMagent` (public trust, Reality Bytes Incorporated), shared with the Warp RMM agent |
| Role | **Artifact Signing Certificate Profile Signer**, scoped to that certificate profile only |

These IDs are in `.github/workflows/build.yml`; none of them is a secret.

## Optional hardening
In GitHub → Settings → Environments → `signing`, set *Deployment branches and tags* to `main` and `v*` tags,
so a build on any other branch can't get a signing token.

## Revoking
Delete the app registration `github-rbi-dictate-signing` in Entra ID (or just its federated credential or role
assignment). The Warp RMM agent's signing is separate and unaffected.

## Notes
- The uninstaller that Inno Setup generates (`unins000.exe`) isn't signed yet. Windows doesn't show
  SmartScreen for it because it's launched from Settings → Apps; signing it is a possible follow-up.
- If the certificate profile is ever renamed or replaced, update `SIGNING_PROFILE` in the workflow and move the
  role assignment to the new profile.
