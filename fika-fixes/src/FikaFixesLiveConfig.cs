using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace FikaFixes;

internal static class FikaFixesLiveConfig
{
	private static readonly ConcurrentDictionary<string, Func<string>> Reloads = new ConcurrentDictionary<string, Func<string>>(StringComparer.OrdinalIgnoreCase);

	internal static void Register(string relativePath, Func<string> reload)
	{
		Reloads[relativePath.Replace('\\', '/')] = reload;
	}

	internal static void RegisterLoader(string relativePath, Func<Task> load)
	{
		Register(relativePath, () =>
		{
			load().GetAwaiter().GetResult();
			return "reloaded and applied to the running server (no restart needed)";
		});
	}

	internal static bool CanReload(string relativePath)
	{
		return Reloads.ContainsKey(relativePath.Replace('\\', '/'));
	}

	internal static string Reload(string relativePath)
	{
		if (Reloads.TryGetValue(relativePath.Replace('\\', '/'), out Func<string> value))
		{
			try
			{
				return value();
			}
			catch (Exception ex)
			{
				return "saved, but applying it failed: " + ex.Message;
			}
		}
		return "saved (this config is read at startup - restart the server to apply it)";
	}
}
