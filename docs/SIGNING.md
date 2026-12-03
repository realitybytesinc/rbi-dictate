# Code signing

The GitHub build signs `rbi-dictate.exe` (plus the app's own DLLs) and `rbi-dictate-setup.exe` with the RBI
certificate in **Azure Artifact Signing** (formerly Trusted Signing), using
[azure/artifact-signing-action](https://github.com/Azure/artifact-signing-action).
Signing is skipped until the settings below exist, and is never done for pull requests.

## One-time setup

You need: the Artifact Signing account and certificate profile RBI already uses, and permission to create an
App Registration in Entra ID (or reuse one another repo already signs with).

1. **App registration** (Entra ID → App registrations): create one, e.g. `github-rbi-dictate-signing`, or reuse
   an existing signing one. Note its *Application (client) ID* and the *Directory (tenant) ID*. Under
   *Certificates & secrets*, create a client secret and copy its value.
2. **Permission**: in the Azure portal, open the Artifact Signing account → the certificate profile →
   *Access control (IAM)* → add role assignment **Artifact Signing Certificate Profile Signer** for that app.
3. **GitHub** (this repo → Settings → Secrets and variables → Actions):

   | Kind | Name | Value |
   |---|---|---|
   | Secret | `AZURE_TENANT_ID` | Directory (tenant) ID |
   | Secret | `AZURE_CLIENT_ID` | Application (client) ID |
   | Secret | `AZURE_CLIENT_SECRET` | the client secret value |
   | Variable | `ARTIFACT_SIGNING_ENDPOINT` | the account's endpoint for its region, e.g. `https://eus.codesigning.azure.net/` (shown on the account's Overview page as *Account URI*) |
   | Variable | `ARTIFACT_SIGNING_ACCOUNT` | the Artifact Signing account name |
   | Variable | `ARTIFACT_SIGNING_PROFILE` | the certificate profile name |

   If these are already defined at the **organization** level for other repos, grant this repo access to them
   instead of creating new ones.

4. Re-run the latest build (Actions → build → *Re-run all jobs*). The **Check signatures** step should print
   `Valid` with the Reality Bytes subject for both files.

## Notes
- The client secret expires (Entra's maximum is 24 months). When it does, signing fails loudly in the
  "Sign app" step; create a new secret and update `AZURE_CLIENT_SECRET`.
- The uninstaller that Inno Setup generates (`unins000.exe`) isn't signed yet. Windows doesn't show
  SmartScreen for it because it's launched from Settings → Apps, but signing it is a possible follow-up.
- SmartScreen reputation: Artifact Signing certificates are trusted immediately, but a brand-new certificate
  can still show the warning for the first downloads until it builds reputation.
