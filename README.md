# Windows 2019 - Codex App

## 1. Overview and installation

Windows 2019 - Codex App is an independent desktop interface for the [OpenAI Codex CLI](https://github.com/openai/codex). It uses the CLI already installed on your computer. Open a project, browse saved chats, pick a model, attach files or images, and choose which actions Codex can take.

### Download v1.0.2 for Windows x64

| Download | How to use it |
| --- | --- |
| **[Portable EXE](../../releases/download/v1.0.2/Windows-2019-Codex-App.exe)** | Save the file in a dedicated, writable local folder and open it directly. Create a shortcut to that file if you like. Updates replace the file in place. |
| **[MSI installer](../../releases/download/v1.0.2/Windows-2019-Codex-App-Setup-x64.msi)** | Run once under your Windows account. Open **Windows 2019 - Codex App** from Start or the desktop shortcut. Windows Installer handles upgrades and uninstall. |

Both downloads run the same app. Both are unsigned. Compare your file’s SHA-256 with the [published checksums](../../releases/download/v1.0.2/Approved-SHA256.txt) before opening it. Follow any software restrictions on your computer. If Windows blocks the installer, ask your administrator whether portable apps are allowed.

**Requirements** include a Windows x64 desktop, .NET Framework 4.7.2 or later, and an interactive Windows session. On Windows Server 2019, use Desktop Experience. This release was tested on Windows 11.

1. Install the Codex CLI and run `codex login`. Confirm your sign-in with `codex login status`. First launch includes help with setup and [device login](https://learn.chatgpt.com/docs/auth).
2. Open the portable app or install the MSI. In **Settings**, choose **Check CLI** to confirm account status without sending a prompt.
3. Choose a workspace. New chats start in **Temporary** and **Read-only** modes. To keep a conversation, choose **Save to local Codex history** before sending your first message. Right-click a saved chat to archive it.

**App zoom** starts at 90%. Hold **Ctrl** and scroll down to zoom out or up to zoom in. You can also use **Ctrl + minus**, **Ctrl + plus**, or the buttons under **Settings → App zoom**. Press **Ctrl + 0** or click the percentage to return to 100%. The app remembers your choice from 60% to 200% on this computer. A small window may temporarily limit zoom to keep controls visible.

When you snap the window to a narrow space, the sidebar folds away. Press **Ctrl+B** to open it over the chat and **Esc** to close it. Widening the window restores your previous sidebar choice.

**Future updates** are checked at launch. Turn off **Check for updates on launch** in Settings to check manually. Choose **Update and restart** to install a release. Public updates require no GitHub sign-in.

<details>
<summary>Preview with sample workspaces</summary>

![Temporary chat with sample projects](docs/new-chat.png)

</details>

## 2. Security, privacy and release approval

**The desktop client has no analytics service, advertising ID, crash uploader or developer-operated backend.** Check your Codex account, provider and workspace before sharing sensitive information.

| Component | Data and controls |
| --- | --- |
| Desktop | [Bridge.cs](Bridge.cs) launches `codex app-server` over local [standard input and output](https://learn.chatgpt.com/docs/app-server). The handshake supplies the client name and version. The UI requests account status, models, projects and conversations. It keeps drafts and displayed messages in memory. It writes no chat database, token cache or application log. Copied diagnostics omit paths, accounts and raw error output. |
| Preferences | [Library.cs](Library.cs) protects theme, zoom, model, reasoning effort, added folders, explicitly selected CLI and update settings with Windows DPAPI for the current user. Reset them by closing the app and removing `%LOCALAPPDATA%\Windows2019CodexApp\preferences.json`. Files in the adjacent `Scratch` workspace and cached installers in `Updates` can remain after uninstall. |
| Codex and tools | Prompts, attachments, paths, tool results and context may reach the configured provider. Codex controls its own [credentials](https://learn.chatgpt.com/docs/auth), local logs, sessions and databases under `CODEX_HOME` or the Windows credential store. The CLI [can transmit an installation ID](https://github.com/openai/codex/blob/rust-v0.175.0/codex-rs/core/src/client.rs#L2991-L3009). Project instructions, connected tools, Git credentials and provider or organization retention policies still apply. |
| Files and access | [Composer.cs](Composer.cs) sends text extracts with filenames, encodes clipboard images in memory and asks before sending original photos or full paths. Originals can include location metadata. Read-only can still read files. Workspace write permits edits. Full access requires confirmation and permits unrestricted commands under the Windows account. |
| Updates | [PublicGitHub.cs](PublicGitHub.cs) checks GitHub over HTTPS without credentials or cookies. GitHub sees the IP address, app name, repository and requested assets. If GitHub returns 404 for the repository, [PrivateGitHub.cs](PrivateGitHub.cs) retries that same repository using the signed-in [GitHub CLI](https://cli.github.com/) under `%ProgramFiles%`. Only a private repository accessible to that account qualifies on retry. The app ignores inherited token variables, requests GitHub CLI telemetry and notifications off, and ships no token. Disable **Check for updates on launch** for manual checks only. Offline or failed checks do not prevent using Codex. |

The client requests optional CLI analytics, feedback, telemetry exports, memory generation and use, and `history.jsonl` persistence off for the child process. It leaves your CLI configuration unchanged. [Managed settings](https://learn.chatgpt.com/docs/config-file/config-reference) can override these requests. Temporary chats require CLI confirmation of ephemeral mode. They cannot guarantee zero retention by the provider, organization or operating system.

**Release policy.** [Updater.cs](Updater.cs) verifies the project’s numeric GitHub repository and owner IDs before checking for updates. Only newer, stable, immutable releases published by the owner qualify. The owner must upload the EXE, MSI and an approval file matching the repository, version and both SHA-256 checksums. Commits, tags, drafts and previews alone cannot trigger an update. The app checks the release again before downloading and verifies the downloaded file. Installed copies use [Windows Installer](DesktopInstall.cs). Portable copies keep a backup. These checks rely on GitHub and the security of the owner’s account. They do not provide Windows publisher signing.

**Build and verify.** Install a modern .NET SDK and the .NET Framework 4.7.2 targeting pack. In Windows PowerShell run the following.

```powershell
.\build.ps1
.\tests\PrivacyChecks.ps1
.\tests\UpdateChecks.ps1
.\tests\ResizeChecks.ps1
.\installer\build.ps1
```

**Maintainers.** Review and test each candidate. Only after manual approval from the owner, run `.\installer\approve.ps1 -ApprovedTag v1.0.2` with the approved tag. Upload the exact EXE, MSI and generated `Approved-SHA256.txt` to a draft under that tag. Verify the hashes before publishing a stable [immutable release](https://docs.github.com/en/code-security/concepts/supply-chain-security/immutable-releases). Do not rebuild or modify an approved file. There is no automatic promotion or publication.
