# Using Freefall with the TAMU Gateway

This independent fork adds **TAMU Gateway** to Freefall 0.3.0 for [Apple silicon Macs](#build-the-mac-app) and [Windows x64](#windows-x64-preview). Each person uses their own gateway access. A ChatGPT sign-in, OpenAI API key and local Ollama installation are unnecessary for this setup.

## Before you start

Connect through **Cloudflare One** using your university sign-in. Follow the [Texas A&M System gateway setup guide](https://docs.tamus.ai/api-services/gateway/) for your campus and use the value it specifies for the API key field. Never enter your university password or a browser session token in Freefall.

## Build the Mac app

Use macOS 14 or newer, Apple Command Line Tools with Swift 6, and Python 3.12 or 3.13 for local speech. If you need the Command Line Tools, run `xcode-select --install` and finish the macOS installer first. If you use `uv` without a local Python 3.12 or 3.13 installation, run `uv venv --python 3.13 .venv` in the fresh checkout before `make app-adhoc`.

The build keeps its virtual environment and app inside the checkout. Leave the folder in place afterwards. It records the engine path in `~/Library/Application Support/Freefall/brain.json`. If you have another build, quit Freefall and back up that file if it exists. Freefall builds share app settings, history and Keychain entries on this Mac.

```sh
git clone --branch tamu-gateway https://github.com/llwhite1/freefall-tamu-gateway.git
cd freefall-tamu-gateway
make app-adhoc
open app/build/Freefall.app
```

With GitHub Desktop, clone this repository, select **tamu-gateway**, open the repository in Terminal and run the last two lines. The upstream installer and DMG install stock Freefall. Use the app built in this folder for the gateway option.

## Connect on Mac

1. Open Calculator and display a sample number. Choose **Use TAMU Gateway** on the model setup screen. For an existing installation, open **Settings → Models → Provider and model** and select **TAMU Gateway**.
2. Keep **Gemma 4 31B** or select **Ornith 1.5 397B**. Paste your own gateway API key in the secure field. During setup, **Check and save** checks access to the gateway model list and stores the key in your login Keychain. In Settings, confirm that **TAMU_API_KEY** appears under **API keys**, paste your key and click **Save**. Never put a key in the checkout, issues, screenshots or command history.
3. Keep **Start the brain automatically** enabled and leave the Brain address at `ws://127.0.0.1:8765/v1/session`. On the disclosure page, select **Private mode** and choose **Calculator**. Read the disclosure and review the macOS permission requests. The app needs to verify its own local engine before capture starts.
4. Keep **Dry-run** selected on the Practice page. A first-time TAMU setup defaults to Private mode and Dry-run. Existing choices persist, so check **Settings → Privacy** and **Settings → General** if you already use Freefall. Keep Calculator visible and type “What number does Calculator display?” Use content appropriate for the remote gateway. Private mode can include more than one window of the selected app.
5. For optional voice input, open **Settings → Voice**, download **Whisper Turbo** and hold **Control + Space** to speak. You can type without downloading speech weights.

To switch, finish the current task and use **Settings → Models → Provider and model**. Gemma is the initial selection. Changing the model restarts the engine and the app remembers the selection. Press **Escape** twice to stop an active task. Dry-run plans actions without posting input. Background and Drive can perform real actions.

## Windows x64 preview

**Get the portable build.** Sign in to GitHub, open [Windows TAMU preview](https://github.com/llwhite1/freefall-tamu-gateway/actions/workflows/windows-tamu.yml), select a successful run on `tamu-gateway` and download **Freefall-TAMU-Windows-x64** under Artifacts. Extract the download, then extract **Freefall-TAMU-x64.zip** to a short, user-owned folder. Keep the whole folder together. The preview is unsigned. If Windows blocks it, stop and check with your IT team. The upstream MSI has a different launcher.

1. Connect to Cloudflare One and open Calculator. Put a sample number on its display and leave it visible.
2. Open **Freefall-TAMU.exe**. Enter your gateway key in the masked field if it is empty. The launcher can also use an existing `TAMU_API_KEY` or `TAMUS_AI_FRAMEWORK_API_KEY` in its environment, in that order. It does not save keys to disk.
3. Keep **Gemma 4 31B**, **CalculatorApp** and **Dry-run**. Use the sample request and click **Start dry-run**. Read the console prompt and approve only if you agree to the sharing described. Windows remembers consent for the recipient. The result appears in the launcher.
4. To try **Ornith 1.5 397B**, change **Model** after the task ends and repeat. Reopening the launcher selects Gemma again. For another target, enter the app's executable name. All windows belonging to the selected process may be shared. Use a dedicated app with sample data.

The preview accepts typed requests. Each task starts its own local engine, checks its identity and selected model before capture, and stops the engine when the task ends. The safety checker runs locally. Speech, app notes and the external pointer are off. **Background** can act on the target and resets after the run. Some Windows apps ignore background input. **Press Escape twice** to stop, or close the task console if an elevated window has keyboard focus.

### Build the Windows ZIP from source

Use PowerShell 7, Git, x64 Python 3.13 with pip and venv, Rust 1.98.1 with the MSVC build tools, and the .NET Framework 4.x C# compiler. Run from a short checkout path. Use a fresh PowerShell process for the build.

```powershell
git clone --branch tamu-gateway https://github.com/llwhite1/freefall-tamu-gateway.git
Set-Location freefall-tamu-gateway
$python = py -3.13 -c "import sys; print(sys.executable)"
pwsh -NoProfile -File clients/windows/packaging/build-msi.ps1 -TamuPortable -HostPython $python
```

The build extracts and tests the archive using a dummy key. It verifies both model selections through the bundled engine with no task, capture or inference. The ZIP and its SHA-256 file are in `clients\windows\packaging\out\tamu`. To update, extract a new build into a fresh folder. The portable version leaves the existing MSI and system PATH alone.

## Where the data goes

On Windows the launcher passes the key through the child environment and the typed request through the local client command line. Avoid sensitive requests and never share process dumps. The gateway receives the request, app imagery and relevant accessibility text even in Dry-run. The local engine verifies HTTPS using Windows trusted certificates.

The Mac app passes the gateway key to its own engine through the child process environment. Avoid sharing process environment dumps. The key check uses `GET https://gateway.api.tamu.ai/v1/models`. The planner sends screenshots, request text, speech transcripts, relevant app text, and enabled memory or app notes to `https://gateway.api.tamu.ai/v1/chat/completions`. Dry-run still sends requests. Check what you are sharing before starting.

| Choice | Gateway model ID |
| --- | --- |
| Gemma 4 31B (default) | `google/gemma-4-31B-it` |
| Ornith 1.5 397B | `ornith-ai/Ornith-1.5-397B` |

The default output limit per planning turn is 600 tokens for Gemma and 2,048 for Ornith. Ornith counts reasoning toward this limit and can run out before returning an action. A higher limit can increase time and token use. An explicit `max_tokens` in the active configuration takes precedence over the default.

The gateway preset uses a 0–1000 coordinate grid, local safety checks, on-device transcription and the Mac system voice for spoken replies. Live microphone streaming and the separate pointer service are disabled in this mode. Both the desktop app and the Python provider use the fixed gateway address. The Python provider reads `TAMU_API_KEY` and accepts `tamu:google/gemma-4-31B-it` and `tamu:ornith-ai/Ornith-1.5-397B` as planner specifications.

### Keeping a Windows task on this computer

**Freefall-TAMU.exe always uses the remote gateway.** Private mode limits which windows Freefall shares. Dry-run prevents input. Both still send data to the selected planner. Keep sensitive material out of every window of the selected app.

For local inference, use the generic `bin\freefall-windows.exe` client with a locally installed vision model and a server bound to loopback. The generic client defaults to a hosted planner. Start with a clean environment and profile to avoid inheriting settings or credentials for other services.

1. Leave `FREEFALL_WINDOWS_TAMU_MODEL` unset. Select the local planner explicitly, for example `FREEFALL_PROVIDER=ollama:<installed-model>` and `FREEFALL_OLLAMA_BASE_URL=http://127.0.0.1:11434/v1`. Verify the server uses local weights and cannot forward requests to a cloud model. For Ollama, [disable cloud features](https://docs.ollama.com/faq#how-do-i-disable-ollamas-cloud-features).
2. Set `FREEFALL_DECIDER=local`, `FREEFALL_STT=off`, `FREEFALL_POINTER=off`, `FREEFALL_APP_NOTES=false` and `FREEFALL_LOG_SESSIONS=false`. Keep Live off.
3. Use `--private APP` with a dedicated app and start in `--mode dry-run`. Check the client reports a verified brain and no hosted services before sharing. Test with harmless data and outbound network access blocked before relying on offline operation.

## Troubleshooting and updates

- **Missing provider**. Quit all copies of Freefall, check that the branch is `tamu-gateway`, then launch the app inside this checkout. Keep the built app and engine from the same version.
- **Key rejected or expired**. Check your Cloudflare One connection and gateway access. If the key changed, replace it in **Settings → Models**. Access to the model list does not guarantee access to every model. Use the Calculator check to verify a vision request.
- **Speech unavailable**. Use typed input while you check the Python version and the installed speech model under **Voice**.
- **Updating**. The built-in updater follows upstream releases and can replace this fork. Leave automatic updates off for this build. To update, quit the app, run `git pull --ff-only` on this branch, rebuild with `make app-adhoc` and reopen it. An ad hoc rebuild can prompt for Mac permissions again.
- **Going back**. Select another provider in Settings or quit and reopen your previous Freefall build. For another source installation, restore its saved `brain.json` or rebuild from its folder.

This is a community fork of [Freefall v0.3.0](https://github.com/walidboulanouar/freefall/tree/v0.3.0). It has no official university endorsement.
