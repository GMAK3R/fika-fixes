using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace FikaFixes;

public sealed class ProfilePasswordEntry
{
	[JsonPropertyName("Name")]
	public string? Name { get; set; }

	[JsonPropertyName("Password")]
	public string? Password { get; set; }

	[JsonPropertyName("Hint")]
	public string? Hint { get; set; }

	[JsonPropertyName("ResetPending")]
	public bool ResetPending { get; set; }

	[JsonPropertyName("KeyResetPending")]
	public bool KeyResetPending { get; set; }

	[JsonPropertyName("Machine")]
	public string? Machine { get; set; }

	[JsonPropertyName("PendingClientKey")]
	public string? PendingClientKey { get; set; }

	[JsonPropertyName("Ip")]
	public string? Ip { get; set; }

	[JsonPropertyName("Ips")]
	public Dictionary<string, int>? Ips { get; set; }

	[JsonPropertyName("Client")]
	public string? Client { get; set; }
}
