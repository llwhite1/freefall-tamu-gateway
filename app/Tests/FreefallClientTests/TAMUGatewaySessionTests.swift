import Foundation
import Testing
@testable import FreefallCore
@testable import FreefallClient

@Suite struct TAMUGatewaySessionTests {
    @Test func verifiesRouteBeforeStartingSession() throws {
        let spec = "tamu:google/gemma-4-31B-it"
        let token = BrainProofTests.token
        for variant in ["matching", "different model", "remote speech", "remote checker", "no proof"] {
            var config = SessionConfig()
            config.mode = .dryRun
            config.captureEnabled = false
            config.inputTap = false
            config.ownerToken = token
            config.gatewayProvider = spec
            let session = ClientSession(config: config)
            defer { session.close() }
            var sent: [Envelope] = []
            session.connection.sentTap = { sent.append($0) }
            session.opened()
            guard case .object(let object) = try #require(sent.first).data,
                  case .string(let nonce) = object["owner_nonce"] else {
                Issue.record("Missing nonce")
                return
            }
            let proof = BrainLaunch.ownerProof(token: token, role: .brain, nonce: nonce)
            let created = SessionCreated(session: "test", provider: variant == "different model" ? "openai:x" : spec,
                                         decider: variant == "remote checker" ? "openai:x" : "local",
                                         stt: variant == "remote speech" ? "openai:x" : "whisper:turbo",
                                         voice_local: variant != "remote speech", owner_proof: variant == "no proof" ? nil : proof)
            let valid = variant == "matching"
            #expect(session.created(created) == valid)
            #expect(session.brainVerified == valid)
            #expect((session.stateTimer != nil) == valid)
            if !valid {
                session.sendText("hello")
                #expect(sent.map(\.type) == [EventType.sessionCreate])
            }
        }
    }
}
