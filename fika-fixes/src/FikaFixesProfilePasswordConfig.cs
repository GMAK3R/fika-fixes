using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace FikaFixes;

public sealed class FikaFixesProfilePasswordConfig
{
	[JsonPropertyName("Enabled")]
	public bool Enabled { get; set; } = true;

	[JsonPropertyName("RequireSetup")]
	public bool RequireSetup { get; set; } = true;

	[JsonPropertyName("Profiles")]
	public Dictionary<string, ProfilePasswordEntry> Profiles { get; set; } = new Dictionary<string, ProfilePasswordEntry>();

	[JsonPropertyName("DiscordWebhook")]
	public string? DiscordWebhook { get; set; }

	[JsonPropertyName("DiscordPing")]
	public string? DiscordPing { get; set; }

	[JsonPropertyName("PublicUrl")]
	public string? PublicUrl { get; set; }
}
