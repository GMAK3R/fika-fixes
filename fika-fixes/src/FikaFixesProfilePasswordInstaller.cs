using System;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class FikaFixesProfilePasswordInstaller(ProfilePasswordSelectPatch selectPatch, ISptLogger<FikaFixesProfilePasswordInstaller> logger) : IOnLoad
{
	public Task OnLoadAsync(CancellationToken cancellationToken)
	{
		try
		{
			((AbstractPatch)selectPatch).Enable();
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] profile password: the select gate could not be applied - characters are not refused (" + ex.Message + ").", (Exception)null);
		}
		return Task.CompletedTask;
	}
}
