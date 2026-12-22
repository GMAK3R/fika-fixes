using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;

namespace FikaFixes;

/// <summary>
/// Compatibility bridge for FikaServer on 5.0.0 builds that dropped HttpConfig.TrustedProxies.
///
/// FikaServer's DI constructor calls <c>FikaDIConstruct.AddTrustedProxies</c>, which appends the
/// configured proxies to <c>HttpConfig.TrustedProxies</c>. On a build where that property is gone
/// the call dies with "Method not found" before the server finishes starting. The method cannot be
/// patched directly (the missing member is inside its own body), but the async state machine that
/// calls it contains no such reference - so this removes just that call. Nothing else of Fika is
/// touched; the only effect is that forward-proxy addresses are not registered.
///
/// This has to be in place before the DI constructors run, so it is started from a module initializer
/// (the moment the mod assembly is loaded) rather than from OnLoad.
/// </summary>
[Injectable]
public class FikaServerCompat(ISptLogger<FikaServerCompat> logger) : IOnLoad
{
    private static readonly Harmony HarmonyInstance = new("com.harmonyzt.fikafixes.fikacompat");

    private static int _watched;
    private static int _patched;

    internal static string Status = "not started";
    internal static string LayoutStatus = "not checked";
    internal static string? LastError;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            logger.Info("[FikaFixes] FikaServer compatibility: directory layout - " + LayoutStatus + ".",
                (Exception)null);

            if (!NeedsCompat())
            {
                return Task.CompletedTask;
            }

            if (Volatile.Read(ref _patched) == 1)
            {
                logger.Success(
                    "[FikaFixes] FikaServer compatibility: the removed HttpConfig.TrustedProxies call was skipped - " +
                    "FikaServer can start on this SPT build.", (Exception)null);
            }
            else
            {
                logger.Warning(
                    "[FikaFixes] FikaServer compatibility: this SPT build dropped HttpConfig.TrustedProxies and the " +
                    "FikaServer hook could not be installed - the server may fail to start (update FikaServer).",
                    (Exception)null);
            }
        }
        catch (Exception ex)
        {
            logger.Warning("[FikaFixes] FikaServer compatibility: could not report status (" + ex.Message + ").",
                (Exception)null);
        }

        return Task.CompletedTask;
    }

    /// <summary>Called from the module initializer as soon as this mod's assembly is loaded.</summary>
    internal static void Bootstrap()
    {
        if (Interlocked.Exchange(ref _watched, 1) == 1)
        {
            return;
        }

        try
        {
            // Runs before Fika's pre-load callbacks: give it the directory layout it expects.
            EnsureFikaLayout();

            if (!NeedsCompat())
            {
                Status = "not needed";
                return;
            }

            if (TryPatchLoaded())
            {
                Status = "patched";
            }
            else
            {
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
                Status = "watching";
            }
        }
        catch (Exception ex)
        {
            Status = "bootstrap failed";
            LastError = ex.ToString();
        }
    }

    private static bool NeedsCompat()
    {
        return typeof(SPTarkov.Server.Core.Models.Spt.Config.HttpConfig).GetProperty("TrustedProxies") == null;
    }

    /// <summary>
    /// This SPT build keeps its data under SPT_Data, but FikaServer still builds paths at the runtime
    /// root: &lt;root&gt;/assets/database/locales/global (its locale loader) and &lt;root&gt;/database (its
    /// caches). Without them the server stops in Fika's pre-load step with
    /// "Could not find a part of the path ...\assets\database\locales\global". A junction is used when
    /// the OS allows it; otherwise the global locale files are copied and a caches folder is created.
    /// </summary>
    private static void EnsureFikaLayout()
    {
        try
        {
            string root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string dataDatabase = Path.Combine(root, "SPT_Data", "database");
            if (!Directory.Exists(dataDatabase) ||
                !Directory.Exists(Path.Combine(root, "user", "mods", "fika-server")))
            {
                LayoutStatus = "not needed";
                return;
            }

            bool assets = EnsureLinked(Path.Combine(root, "assets", "database"), dataDatabase);
            string own = EnsureOwnDatabase(root, dataDatabase);
            LayoutStatus = (assets ? "assets/database ok" : "assets/database FAILED") + ", " + own;
        }
        catch (Exception ex)
        {
            LayoutStatus = "failed: " + ex.Message;
        }
    }

    /// <summary>
    /// &lt;root&gt;/database is Fika's OWN cache folder (friendRequests.json / playerRelations.json), not
    /// SPT's database. It must be a real directory: linking it at SPT_Data/database made SPT's importer
    /// pick those cache files up as database tables and abort. An earlier build of this mod created that
    /// link - this replaces it and moves any cache files that landed in SPT's database back out.
    /// </summary>
    private static string EnsureOwnDatabase(string root, string dataDatabase)
    {
        string path = Path.Combine(root, "database");
        bool removedLink = false;
        try
        {
            var info = new DirectoryInfo(path);
            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                // Deletes the junction itself; SPT_Data/database and everything in it is untouched.
                info.Delete();
                removedLink = true;
            }
        }
        catch
        {
        }

        Directory.CreateDirectory(path);

        int moved = 0;
        foreach (string name in new[] { "friendRequests.json", "playerRelations.json" })
        {
            try
            {
                string polluted = Path.Combine(dataDatabase, name);
                string own = Path.Combine(path, name);
                if (!File.Exists(polluted))
                {
                    continue;
                }

                if (File.Exists(own))
                {
                    File.Delete(polluted);
                }
                else
                {
                    File.Move(polluted, own);
                }
                moved++;
            }
            catch
            {
            }
        }

        return "database own" + (removedLink ? " (link replaced)" : string.Empty) +
               (moved > 0 ? ", " + moved + " Fika cache file(s) moved out of SPT_Data" : string.Empty);
    }

    private static bool EnsureLinked(string linkPath, string targetPath)
    {
        bool isAssetsDatabase = string.Equals(Path.GetFileName(Path.GetDirectoryName(linkPath)), "assets",
            StringComparison.OrdinalIgnoreCase);
        if (Directory.Exists(linkPath) &&
            (!isAssetsDatabase || Directory.Exists(Path.Combine(linkPath, "locales", "global"))))
        {
            return true;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var start = new System.Diagnostics.ProcessStartInfo("cmd.exe",
                    "/c mklink /J \"" + linkPath + "\" \"" + targetPath + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var process = System.Diagnostics.Process.Start(start);
                if (process != null)
                {
                    process.StandardOutput.ReadToEnd();
                    process.StandardError.ReadToEnd();
                    process.WaitForExit(5000);
                    if (process.ExitCode == 0 && Directory.Exists(linkPath))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
        }

        // Fallback without links: Fika's locale loader only needs the global locale files; its cache
        // services only need a writable database folder.
        try
        {
            if (!isAssetsDatabase)
            {
                Directory.CreateDirectory(linkPath);
                return true;
            }

            string source = Path.Combine(targetPath, "locales", "global");
            string destination = Path.Combine(linkPath, "locales", "global");
            Directory.CreateDirectory(destination);
            if (Directory.Exists(source))
            {
                foreach (string file in Directory.GetFiles(source, "*.json"))
                {
                    File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs args)
    {
        try
        {
            if (!string.Equals(args.LoadedAssembly.GetName().Name, "FikaServer", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            TryPatch(args.LoadedAssembly);
        }
        catch
        {
        }
    }

    private static bool TryPatchLoaded()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (string.Equals(assembly.GetName().Name, "FikaServer", StringComparison.OrdinalIgnoreCase))
            {
                return TryPatch(assembly);
            }
        }

        return false;
    }

    private static bool TryPatch(Assembly assembly)
    {
        if (Volatile.Read(ref _patched) == 1)
        {
            return true;
        }

        try
        {
            Type? stateMachine = assembly
                .GetTypes()
                .FirstOrDefault(type => type.Name.Contains("OnDIConstructAsync", StringComparison.Ordinal)
                                        && type.GetMethod("MoveNext", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null);

            MethodInfo? moveNext = stateMachine?.GetMethod("MoveNext",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (moveNext == null)
            {
                return false;
            }

            HarmonyInstance.Patch(moveNext,
                transpiler: new HarmonyMethod(typeof(FikaServerCompat).GetMethod(nameof(Transpiler),
                    BindingFlags.Static | BindingFlags.NonPublic)));

            Interlocked.Exchange(ref _patched, 1);
            Status = "patched";
            Console.WriteLine("[FikaFixes] FikaServer compatibility: skipped the removed HttpConfig.TrustedProxies call.");
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.ToString();
            return false;
        }
    }

    /// <summary>
    /// Replaces <c>call FikaDIConstruct.AddTrustedProxies(serviceCollection, trustedProxies)</c> with two
    /// pops - the two arguments are already on the stack, so the stack stays balanced.
    /// </summary>
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (CodeInstruction code in instructions)
        {
            if (code.opcode == OpCodes.Call && code.operand is MethodInfo called &&
                string.Equals(called.Name, "AddTrustedProxies", StringComparison.Ordinal))
            {
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Pop);
                continue;
            }

            yield return code;
        }
    }
}

/// <summary>
/// DI-constructor hook: SPT runs every mod's IOnDIConstruct before Fika's own - a second chance to
/// install the patch in case the module initializer has not run yet.
/// </summary>
[Injectable]
public class FikaServerCompatDIConstruct : IOnDIConstruct
{
    public static Task OnDIConstructAsync(Microsoft.Extensions.DependencyInjection.IServiceCollection serviceCollection,
        CancellationToken cancellationToken)
    {
        FikaServerCompat.Bootstrap();
        return Task.CompletedTask;
    }
}

/// <summary>The module initializer hook - see <see cref="FikaServerCompat"/>.</summary>
internal static class FikaServerCompatBootstrap
{
    [ModuleInitializer]
    internal static void Init()
    {
        FikaServerCompat.Bootstrap();
    }
}
