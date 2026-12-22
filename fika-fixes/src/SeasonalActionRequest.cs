namespace FikaFixes;

/// <summary>A seasonal action sent by the client. Recovered by hand: the decompiler could not produce it,
/// so it derives from the item-router base request, which is a record.</summary>
public record SeasonalActionRequest : SPTarkov.Server.Core.Models.Eft.Common.Request.BaseInteractionRequestData
{
    public string? Action { get; set; }

    public string? SeasonId { get; set; }

    public int? Value { get; set; }
}
