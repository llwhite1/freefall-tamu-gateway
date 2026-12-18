import Foundation
import FreefallCore
import FreefallClient
import Testing
@testable import FreefallApp

@MainActor struct TAMUGatewayAppTests {
    @Test func gatewayStartsWithAnAppPickerAndDryRunAndCanFinish() async {
        let state = onboardingState()
        // The shared fixture explicitly selects Whole screen. Simulate a new user.
        state.defaults.removeObject(forKey: "captureMode")
        state.defaults.removeObject(forKey: "mode")
        state.chooseModel(TAMUGateway.name)
        #expect(state.captureMode == .app && state.sharedApp == nil)
        #expect(state.mode == .dryRun && state.effectiveMode == .dryRun)
        #expect(state.disclosureText.contains("the app you choose"))
        let share = OnboardingView(state: state, flow: .walked(to: .share))
        #expect(!share.primaryEnabled)
        var requests = 0
        state.showDisclosure = { requests += 1 }
        state.ensureBrain = { _, _ in Issue.record("No app selected") }
        state.consent.accept(state.shownRecipients) // even an earlier consent is insufficient
        state.connect()
        #expect(requests == 1 && state.session == nil)
        state.privateApp = "TextEdit"
        #expect(share.primaryEnabled)
        var flow = OnboardingFlow.walked(to: .share)
        let facts = OnboardingFlow.Facts(consentCovered: state.disclosureAccepted)
        #expect(flow.next(facts) && flow.step == .permissions)
        #expect(flow.next(facts) && flow.step == .voice)
        #expect(flow.next(facts) && flow.step == .practice)
        #expect(flow.canFinish(facts))
        let practice = await spoken(.practice, state)
        for name in ["Dry-run", "Guide", "Background"] {
            #expect(practice.contains { $0.label.hasPrefix("Mode: \(name)") })
        }
    }

    @Test func gatewayPreservesExplicitSharingAndModeChoicesIndependently() {
        let state = onboardingState() // explicitly set to Whole screen
        state.defaults.removeObject(forKey: "mode")
        state.chooseModel(TAMUGateway.name)
        #expect(state.captureMode == .screen && state.mode == .dryRun)
        state.mode = .guide
        state.captureMode = .app
        state.privateApp = "TextEdit"
        state.chooseModel("OpenAI")
        state.chooseModel(TAMUGateway.name)
        #expect(state.mode == .guide && state.captureMode == .app && state.sharedApp == "TextEdit")
        state.mode = .background
        state.captureMode = .screen
        let resumed = AppState(store: state.defaults)
        #expect(resumed.usesTAMUGateway && resumed.mode == .background && resumed.captureMode == .screen)
        state.defaults.removeObject(forKey: "captureMode")
        let implicitCapture = AppState(store: state.defaults)
        #expect(implicitCapture.mode == .background && implicitCapture.captureMode == .app)
    }

    @Test func selectingAPresetDoesNotRequireChatGPTOrBorrowCloudSpeech() {
        let state = onboardingState()
        state.chatgptSignIn = .missing
        state.voiceEngine = .openai
        var changed = 0
        state.applyBrainSettings = { changed += 1 }
        state.chooseModel("TAMU Gateway")
        #expect(state.brainProviderSpec == "tamu:google/gemma-4-31B-it")
        #expect(state.brainAccounts == ["TAMU_API_KEY"])
        #expect(state.brainArguments == ["--stt", "whisper:turbo", "--decider", "local"])
        #expect(state.voiceKeptLocal && state.speechSettings.engine == .system)
        #expect(!state.disclosureAccepted)
        #expect(state.disclosureText.contains("gateway.api.tamu.ai"))
        #expect(state.disclosureText.contains("speech transcripts"))
        state.chooseGatewayModel(TAMUGateway.ornith)
        state.chooseGatewayModel("not-a-preset")
        #expect(changed == 2 && state.brainProviderSpec == "tamu:ornith-ai/Ornith-1.5-397B")
        state.speechModel = "whisper:small"
        #expect(state.brainArguments == ["--stt", "whisper:small", "--decider", "local"])
        state.chooseModel("OpenAI")
        #expect(state.speechSettings.engine == .openai)
        #expect(state.brainArguments == ["--stt", "whisper:small"])
    }

    @Test func switchingFromPreviewClearsQueuedInputAndRequiresNewConsent() {
        let state = onboardingState()
        state.consent = Disclosure.Consent()
        state.ensureBrain = { _, _ in } // a preview waiting for the local brain
        state.runFirstLook()
        #expect(state.firstLook && !state.pendingText.isEmpty)
        state.needsDisclosure = true
        state.chooseModel(TAMUGateway.name)
        #expect(!state.firstLook && state.pendingText.isEmpty)
        #expect(!state.needsDisclosure && !state.disclosureAccepted)
        #expect(state.brainProviderSpec == "tamu:google/gemma-4-31B-it")
        state.acceptDisclosure()
        #expect(state.status == .off && state.session == nil)
    }

    @Test func manualOrRemoteBrainCannotReceiveGatewayInput() {
        let state = onboardingState()
        state.chooseModel(TAMUGateway.name)
        state.consent.accept(state.shownRecipients)
        state.ensureBrain = { _, _ in Issue.record("Unexpected process launch") }
        for auto in [false, true] {
            state.autoStartBrain = auto
            state.brainURL = auto ? "wss://brain.example/v1/session" : Freefall.defaultBrainURL
            state.pendingText = ["test"]
            state.connect()
            #expect(state.session == nil && state.pendingText.isEmpty)
            #expect(state.brainNote?.contains("local brain") == true)
        }
    }

    @Test func onboardingShowsBothPresetsAndOnDeviceSpeech() async {
        let state = onboardingState()
        let start = await spoken(.agent, state)
        #expect(start.contains { $0.label == "Use TAMU Gateway" })
        state.chooseModel(TAMUGateway.name)
        let setup = await spoken(.agent, state)
        for name in ["TAMU Gateway API key", "Model: Gemma 4 31B", "Model: Ornith 1.5 397B"] {
            #expect(setup.contains { $0.label == name }, "\(name) missing")
        }
        let voice = await spoken(.voice, state)
        #expect(voice.contains { $0.label == "Download Whisper Turbo" })
        #expect(!voice.contains { $0.label == "Cloud speech to text" || $0.label == "Reply voice: OpenAI" })
    }
}
