using System;
using UnityEngine;

namespace FikaFixes;

public sealed class ProfilePasswordPrompt : MonoBehaviour
{
	public ProfilePasswordPrompt(IntPtr pointer)
		: base(pointer)
	{
	}

	private void OnGUI()
	{
		try
		{
			ProfilePasswordGate.DrawGui();
		}
		catch
		{
		}
	}

	private void Update()
	{
		ProfilePasswordGate.PumpMainThread();
	}
}
