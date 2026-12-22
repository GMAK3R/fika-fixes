using System.Collections.Generic;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Web;
using SemanticVersioning;

namespace FikaFixes;

public sealed class FikaFixesMetadata : IModMetadata, IModBlazorMetadata
{
	public string ModGuid { get; init; } = "com.harmonyzt.fikafixes";

	public string Name { get; init; } = "fika-fixes";

	public string Author { get; init; } = "Avehulian";

	public List<string>? Contributors { get; init; }

	public SemanticVersioning.Range SptVersion { get; init; } = new SemanticVersioning.Range("~5.0.0", false);

	public SemanticVersioning.Version Version { get; init; } = new SemanticVersioning.Version("3.0.14", false);

	public bool HasPrepatcher { get; init; }

	public List<string>? Incompatibilities { get; init; }

	public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }

	public string? Url { get; init; }

	public string License { get; init; } = "MIT";

	public string? WWWRootUrl { get; init; }

	public string? HomePage { get; init; } = "/fika-fixes";

	public string? HomePageDescription { get; init; } = "Edit this mod's configs live - saving a file applies it to the running server, no restart needed.";

	public FikaFixesMetadata()
	{
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		//IL_0032: Expected Obj, but got Unknown
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_0043: Expected Obj, but got Unknown
	}
}
