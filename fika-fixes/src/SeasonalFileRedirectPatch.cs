using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalFileRedirectPatch : AbstractPatch
{
	public SeasonalFileRedirectPatch()
		: base((string)null)
	{
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(FileUtil), "WriteFileAsync", new Type[3]
		{
			typeof(string),
			typeof(string),
			typeof(CancellationToken)
		}, (Type[])null);
	}

	[PatchPrefix]
	private static void Prefix(ref string filePath)
	{
		try
		{
			string text = SeasonalCharacterProfiles.RedirectProfilePath(filePath);
			if (text != null)
			{
				filePath = text;
			}
		}
		catch
		{
		}
	}
}
