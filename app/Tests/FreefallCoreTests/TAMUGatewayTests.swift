import Foundation
import Testing
@testable import FreefallCore

@Suite struct TAMUGatewayTests {
    @Test func presetsAndKeyIsolation() {
        let gateway = "TAMU Gateway"
        #expect(ModelChoice.preselectedModel(provider: gateway) == "google/gemma-4-31B-it")
        #expect(BrainLaunch.spec(provider: gateway, model: "") == "tamu:google/gemma-4-31B-it")
        #expect(BrainLaunch.spec(provider: gateway, model: TAMUGateway.ornith) == "tamu:ornith-ai/Ornith-1.5-397B")
        #expect(BrainLaunch.brainKeyAccounts(provider: gateway, liveProvider: "gemini-live:x") == ["TAMU_API_KEY"])
        #expect(BrainLaunch.brainKeyAccounts(provider: gateway, liveProvider: "openai-realtime:x") == ["TAMU_API_KEY"])
        #expect(!BrainLaunch.brainKeyAccounts(provider: "OpenAI", liveProvider: "gemini-live:x").contains("TAMU_API_KEY"))
        #expect(BrainLaunch.everyKeyAccount(stored: []).contains("TAMU_API_KEY"))
        let env = BrainLaunch.childEnvironment(base: ["OPENAI_API_KEY": "inherited", "TAMU_API_KEY": "inherited"],
                                               keys: ["TAMU_API_KEY": "sample"])
        #expect(env["TAMU_API_KEY"] == "sample" && env["OPENAI_API_KEY"] == nil)
        #expect(env["FREEFALL_APP_KEYS"] == "TAMU_API_KEY")
    }

    @Test func keyCheckIgnoresOverridesAndSendsNoPrompt() async {
        for override in ["https://other.example/v1", "http://127.0.0.1:9000"] {
            let result = await KeyCheck.check(provider: TAMUGateway.name, key: " sample ", baseURL: override,
                                              allowCleartext: true) { request in
                #expect(request.url?.absoluteString == "https://gateway.api.tamu.ai/v1/models")
                #expect(request.value(forHTTPHeaderField: "Authorization") == "Bearer sample")
                #expect(request.httpBody == nil && request.httpMethod == "GET")
                return 401
            }
            #expect(result == .refused && !result.saves)
        }
        #expect(Disclosure.baseURL(vendor: "tamu", env: ["FREEFALL_TAMU_BASE_URL": "http://other.example"],
                                   configText: nil) == "https://gateway.api.tamu.ai/v1")
    }

    @Test func disclosureNamesTheRemoteGatewayAndRequiresNewConsent() {
        let destination = "TAMU Gateway at gateway.api.tamu.ai"
        for preset in TAMUGateway.models {
            let recipients = Disclosure.recipients(provider: TAMUGateway.name, model: preset.value,
                                                   liveProvider: "gemini-live:x", openAIKey: true,
                                                   brainSpecs: ["tamu:" + preset.value, "whisper:turbo", "local"])
            #expect(recipients == [destination])
            #expect(!Disclosure.Consent(accepted: ["OpenAI"]).covers(recipients))
            #expect(Disclosure.notesRecipient(provider: TAMUGateway.name, model: preset.value, localBaseURL: nil) == destination)
        }
        // A different service actually reported by a brain is always disclosed.
        #expect(Disclosure.recipients(provider: TAMUGateway.name, liveProvider: nil, openAIKey: false,
                                      brainSpecs: ["openai:x"]) == [destination, "OpenAI"])
    }
}
