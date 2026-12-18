import Foundation

/// The Mac app and its Python brain use the same fixed gateway. The model
/// publisher's name in an id is not another API endpoint or credential.
public enum TAMUGateway {
    public static let name = "TAMU Gateway"
    public static let vendor = "tamu"
    public static let account = "TAMU_API_KEY"
    public static let host = "gateway.api.tamu.ai"
    public static let baseURL = "https://\(host)/v1"
    public static let recipient = "\(name) at \(host)"
    public static let gemma = BrainLaunch.provider(named: name).defaultModel
    public static let ornith = "ornith-ai/Ornith-1.5-397B"
    public static let speech = "whisper:turbo"
    public static let models: [(value: String, title: String)] = [
        (gemma, "Gemma 4 31B"), (ornith, "Ornith 1.5 397B"),
    ]
}
