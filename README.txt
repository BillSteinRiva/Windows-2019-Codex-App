Windows 2019 - Codex App v1.0.2   |   Windows x64

1. Overview and installation

An independent desktop interface for the local Codex CLI. Use Windows
Server 2019 with Desktop Experience or a compatible Windows desktop,
.NET Framework 4.7.2 or later and an interactive Windows session.

1. Install the Codex CLI. Run codex login, then codex login status.
2. Download either file from the project's GitHub Releases page.
   Both files are unsigned. Verify the SHA-256 against Approved-SHA256.txt
   and follow the software policies for your computer.
   - Windows-2019-Codex-App.exe runs directly from a writable local folder.
   - Windows-2019-Codex-App-Setup-x64.msi installs under your account.
     Open Windows 2019 - Codex App from Start or the desktop shortcut.
3. Open Settings > Check CLI to confirm your account without a prompt.

Hold Ctrl and scroll down to zoom out or up to zoom in. Ctrl+0 resets
zoom to 100%. The app starts at 90% and remembers your choice locally.

Future releases are checked at launch. Choose Update and restart to install.

Chats start temporary and read-only. Select Save to local Codex history
before sending to keep a chat. Use Ctrl+N for a new chat, Ctrl+K to
search and Ctrl+O to attach files.

2. Security and data handling

The app communicates with the local Codex CLI over standard input and
output. It has no separate telemetry service, chat database or account
token store. Windows DPAPI protects the preferences file under
%LOCALAPPDATA%\Windows2019CodexApp. The Scratch workspace,
preferences and cached installers under Updates can remain after uninstall.

The CLI, provider and connected tools can process prompts, files and
tool output. The CLI may store logs, identifiers and saved history.
Temporary chats cannot guarantee zero retention. Read-only mode can
read accessible files. Full access permits unrestricted commands under
your account. Original photos can include location metadata.

Launch checks contact only the project's GitHub repository. Public
checks send no login credentials. If the repository returns HTTP 404,
the app tries GitHub CLI for private access to the same repository.
GitHub sees these requests. You can turn launch checks off in Settings.
The updater verifies the project, owner, release approval and package
checksum before installing a version you select.
