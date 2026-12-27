# Rech · Offline dictation

**English** · [Русский](README.ru.md)　|　[Download 2.3.1](https://github.com/dwbidwbitlurp-wq/rech/releases/tag/v2.3.1) · [Checksums](https://github.com/dwbidwbitlurp-wq/rech/releases/download/v2.3.1/SHA256SUMS.txt) · [Test results](docs/testing.md)

![Rech for Windows: live caption, history and settings. Example text only.](docs/cover-en.png)

Hold a key, speak and release. Rech transcribes **Russian, English and Ukrainian** on your CPU. All three models are included. No account, Telegram, API key, cloud inference or per-minute quota. Rech uses [TinyASR](THIRD_PARTY_NOTICES.md), not Whisper.

## Get the app

| Platform | Download | Controls |
| :-- | :-- | :-- |
| Windows 10/11 x64 | [ZIP · 36.8 MB](https://github.com/dwbidwbitlurp-wq/rech/releases/download/v2.3.1/Rech-2.3.1-win-x64.zip) | Hold Caps Lock; tap to toggle case. Ctrl + Caps Lock opens history. |
| Ubuntu 22.04+ x64 | [DEB · 36.7 MB](https://github.com/dwbidwbitlurp-wq/rech/releases/download/v2.3.1/Rech-2.3.1-linux-amd64.deb) | X11: hold Caps Lock, fallback F8/F9. Wayland: manual recording and copy. |
| macOS 13+ · Apple Silicon | [ZIP · arm64](https://github.com/dwbidwbitlurp-wq/rech/releases/download/v2.3.1/Rech-2.3.1-macos-arm64.zip) | Menu bar, F8 or physical Caps Lock when supported. |
| macOS 13+ · Intel | [ZIP · x86_64](https://github.com/dwbidwbitlurp-wq/rech/releases/download/v2.3.1/Rech-2.3.1-macos-x86_64.zip) | Same; some keyboards need Fn + F8. |

### Start at login

**On by default for new installations.** Change it in **History → Settings → Start at login** (Mac: **Open at Login**). This starts Rech when you sign in, not before login. The microphone stays off until you dictate. Updating does not reset your choice.

**Windows.** Extract everything and run `Setup.exe` as a regular user. Setup preselects start at sign-in. Portable copies do not register themselves. For portable use, run `Rech.exe` from a private writable folder. Windows builds are unsigned. [Updating an existing installation](docs/build.md#updating-windows).

**Linux.** From the download folder run `sudo apt install ./Rech-2.3.1-linux-amd64.deb`, then launch **Rech** from the app menu as your regular user. Installing system dependencies may need internet. Use PulseAudio or PipeWire with Pulse support. A Secret Service keyring enables encrypted history. Without it you can opt into a temporary three-item session. First launch sets up a per-user XDG entry. Sign-in starts Rech without displaying history. Reopen it from the app menu. Background startup needs an available keyring; if locked, unlock it and launch Rech. Wayland still requires manual recording. Minimize the window to keep running; closing it exits.

**Mac.** Extract `Rech.app`, move it to Applications and launch it. The bundle is ad-hoc signed, **not notarized**. Check the SHA-256 first. If Gatekeeper blocks it, review the specific app in Privacy & Security; do not disable system protection. Grant microphone access to record. Input Monitoring and Accessibility are optional for shortcuts and insertion. On first launch from Applications, Rech registers a login item. If asked, approve it in System Settings → General → Login Items. [Platform limits and tests](docs/testing.md).

## Dictate without losing a draft

1. Put the caret in an editable field. Hold your shortcut until the waveform appears. Speak, then release all keys. The recognition language can be fixed or **Auto** among the three supported languages. Short Russian and Ukrainian phrases can be confused in Auto; prefer a fixed language when possible.
2. Rech tries to insert into the original field. A changed focus, an unsupported editor or a secure field can block insertion. **Check history before recording again.** The app never presses Send. Manual copy uses the system clipboard.
3. Open **History → Settings**. Pick a shortcut, dark (default) or light theme, and the interface language. Windows supports Caps Lock, F8, F9, Ctrl + F8 and Ctrl + Space. Available shortcuts differ by OS. The UI language follows the system by default (Russian for `ru uk be kk ky uz hy az tg tk`, English otherwise). It does not select your speech language.

| Listening | Live words | Checking |
| :--: | :--: | :--: |
| ![Waveform](docs/screens/compact.png) | ![Caption](docs/screens/strip-en.png) | ![Checking recording](docs/screens/checking-en.png) |

[Dark settings](docs/screens/settings-dark-en.png) · [Light settings](docs/screens/settings-light-en.png) · [History](docs/screens/history-en.png) — actual Windows controls with synthetic examples, not screenshots of Mac or Linux.

**Local history:** up to 50 items total, drafts included, up to 30 days. Retry audio expires after 72 hours or earlier under the audio budget (about 268 MB). Rech periodically prunes data; a crash can lose the newest unwritten portion. Windows uses DPAPI, macOS uses Keychain and Linux uses Secret Service. This does not protect against a compromised user session. [Privacy and retention](SECURITY.md).

**Windows measurements (2.3.0, one PC):** about **46 MB** resident at idle and **110–111 MB** typical during an 11.82-second synthetic dictation, including the decoder; peak **125 MB**. These are not Mac or Linux estimates. [Method and raw measurements](docs/testing.md).

[Build from source](docs/build.md) · [GPL-3.0-or-later](LICENSE) · [Third-party code and models](THIRD_PARTY_NOTICES.md) · [Report an issue without private audio](https://github.com/dwbidwbitlurp-wq/rech/issues)
