using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using Path = System.IO.Path;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public sealed class FikaFixesWebApp(ISptLogger<FikaFixesWebApp> logger, ModHelper modHelper, WebApplicationBuilder builder, FikaFixesProfilePasswords passwords) : IOnLoad
{
	private const string AppRoot = "/fika-fixes";

	private static string _modPath = string.Empty;
	private const string WebAdminFile = "webadmin.json";
	private const string AdminCookie = "fikafixes_webadmin";
	private static string _sessionToken = string.Empty;


	public Task OnLoadAsync(CancellationToken cancellationToken)
	{
		try
		{
			_modPath = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
			EnsureWebAdminFile();
			if (!(AccessTools.Field(typeof(WebApplicationBuilder), "_builtApplication").GetValue(builder) is WebApplication endpoints))
			{
				logger.Error("[FikaFixes] config web app: unable to retrieve the WebApplication - the page is not served.", (Exception)null);
				return Task.CompletedTask;
			}
			endpoints.MapMethods("/fika-fixes", new string[1] { "GET" }, ServePage);
			endpoints.MapMethods("/fika-fixes/api/configs", new string[1] { "GET" }, ServeConfigList);
			endpoints.MapMethods("/fika-fixes/api/save", new string[1] { "POST" }, ServeSave);
			endpoints.MapMethods("/fika-fixes/api/login", new string[1] { "POST" }, Login);
			// The password routes are registered from here too: this OnLoad reliably runs as a startup
			// callback after the web app is built but before the server begins accepting requests, so the
			// routes are live in time for the client (the password class's own OnLoad can run before the
			// app is built - without this, /fika-fixes/profile-password/* answer nothing and the client
			// can't do key verification or ask for a password). The static once-guard makes it safe if the
			// password class's OnLoad already registered them.
			passwords.RegisterRoutes(endpoints);
			logger.Success("[FikaFixes] config web app is live at /fika-fixes (edit the mod's configs and they apply without a restart).", (Exception)null);
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] config web app could not start (" + ex.Message + ").", (Exception)null);
		}
		return Task.CompletedTask;
	}

	private static List<string> ConfigFiles()
	{
		List<string> list = new List<string>();
		string[] array = new string[2] { "config", "spawns" };
		foreach (string folder in array)
		{
			string path = Path.Combine(_modPath, folder);
			if (Directory.Exists(path))
			{
				list.AddRange(from f in Directory.GetFiles(path, "*.json")
					select folder + "/" + Path.GetFileName(f));
			}
		}
		return list.OrderBy((string f) => f, StringComparer.OrdinalIgnoreCase).ToList();
	}

	private static string FullPath(string relative)
	{
		string text = relative.Replace('\\', '/').TrimStart('/');
		if (!ConfigFiles().Contains(text, StringComparer.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("unknown config file");
		}
		return Path.Combine(_modPath, text.Replace('/', Path.DirectorySeparatorChar));
	}

	private static bool IsValidJson(string text)
	{
		try
		{
			JsonDocument.Parse(text, new JsonDocumentOptions
			{
				CommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private readonly record struct WebAdminCreds(string Username, string Password);

	private WebAdminCreds WebAdminCredentials()
	{
		try
		{
			string path = Path.Combine(_modPath, "config", WebAdminFile);
			if (!File.Exists(path))
			{
				return new WebAdminCreds(string.Empty, string.Empty);
			}
			using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
			JsonElement root = doc.RootElement;
			string user = root.TryGetProperty("username", out JsonElement u) ? (u.GetString() ?? "") : "";
			string pass = root.TryGetProperty("password", out JsonElement p) ? (p.GetString() ?? "") : "";
			return new WebAdminCreds(user.Trim(), pass);
		}
		catch
		{
			return new WebAdminCreds(string.Empty, string.Empty);
		}
	}

	private static bool IsLoggedIn(HttpContext context)
	{
		if (string.IsNullOrEmpty(_sessionToken))
		{
			return false;
		}
		return context.Request.Cookies.TryGetValue(AdminCookie, out string? v) && v == _sessionToken;
	}

	private bool Authenticated(HttpContext context)
	{
		return WebAdminCredentials().Password.Length == 0 || IsLoggedIn(context);
	}

	private static string NewToken()
	{
		return Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
	}

	private static void EnsureWebAdminFile()
	{
		try
		{
			string path = Path.Combine(_modPath, "config", WebAdminFile);
			if (File.Exists(path))
			{
				return;
			}
			File.WriteAllText(path, "{\n  \"username\": \"admin\",\n  \"password\": \"\"\n}\n");
		}
		catch
		{
		}
	}

	private async Task Login(HttpContext context)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync());
			string u = doc.RootElement.TryGetProperty("username", out JsonElement ue) ? (ue.GetString() ?? "") : "";
			string p = doc.RootElement.TryGetProperty("password", out JsonElement pe) ? (pe.GetString() ?? "") : "";
			var creds = WebAdminCredentials();
			if (creds.Password.Length == 0 || (u == creds.Username && p == creds.Password))
			{
				_sessionToken = NewToken();
				context.Response.Cookies.Append(AdminCookie, _sessionToken, new CookieOptions
				{
					HttpOnly = true,
					SameSite = SameSiteMode.Lax,
					Path = "/"
				});
				await WriteJson(context, new { ok = true });
			}
			else
			{
				context.Response.StatusCode = 401;
				await WriteJson(context, new { ok = false, error = "wrong username or password" });
			}
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 400;
			await WriteJson(context, new { ok = false, error = ex.Message });
		}
	}

	private async Task ServeConfigList(HttpContext context)
	{
		if (!Authenticated(context))
		{
			context.Response.StatusCode = 401;
			await WriteJson(context, new { error = "not logged in" });
			return;
		}
		try
		{
			var files = ConfigFiles().Select((string relative) =>
			{
				string content;
				try
				{
					content = File.ReadAllText(FullPath(relative));
				}
				catch (Exception ex2)
				{
					content = "// could not read: " + ex2.Message;
				}
				return new
				{
					path = relative,
					content = content,
					live = FikaFixesLiveConfig.CanReload(relative)
				};
			}).ToList();
			await WriteJson(context, new { files });
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] config web app: listing failed (" + ex.Message + ").", (Exception)null);
			await WriteJson(context, new
			{
				error = ex.Message
			});
		}
	}

	private async Task ServeSave(HttpContext context)
	{
		if (!Authenticated(context))
		{
			context.Response.StatusCode = 401;
			await WriteJson(context, new { error = "not logged in" });
			return;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync(), new JsonDocumentOptions
			{
				CommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
			string text = (doc.RootElement.TryGetProperty("path", out var value) ? (value.GetString() ?? "") : "");
			string text2 = (doc.RootElement.TryGetProperty("content", out var value2) ? (value2.GetString() ?? "") : "");
			if (text.Length == 0)
			{
				await WriteJson(context, new
				{
					error = "no file selected"
				});
				return;
			}
			if (!IsValidJson(text2))
			{
				await WriteJson(context, new
				{
					error = "that is not valid JSON - nothing was written"
				});
				return;
			}
			File.WriteAllText(FullPath(text), text2);
			string text3 = FikaFixesLiveConfig.Reload(text);
			logger.Info("[FikaFixes] config web app: '" + text + "' saved - " + text3 + ".", (Exception)null);
			await WriteJson(context, new
			{
				saved = text,
				applied = text3
			});
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] config web app: save failed (" + ex.Message + ").", (Exception)null);
			await WriteJson(context, new
			{
				error = ex.Message
			});
		}
	}


	private static async Task WriteJson(HttpContext context, object payload)
	{
		context.Response.ContentType = "application/json; charset=utf-8";
		await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
	}

	private async Task ServePage(HttpContext context)
	{
		if (!Authenticated(context))
		{
			await WriteLoginPage(context);
			return;
		}
		context.Response.ContentType = "text/html; charset=utf-8";
		string text = string.Empty;
		try
		{
			text = File.ReadAllText(Path.Combine(_modPath, "webapp", "config.html"));
		}
		catch
		{
		}
		if (string.IsNullOrWhiteSpace(text))
		{
			text = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Fika Fixes - config</title></head><body style=\"background:#0d0f12;color:#e8eaed;font-family:Segoe UI,sans-serif;padding:30px\"><h2>Fika Fixes config</h2><p>The page file <code>webapp/config.html</code> is missing - reinstall the mod to restore it.</p></body></html>";
		}
		await context.Response.WriteAsync(text);
	}

	private async Task WriteLoginPage(HttpContext context)
	{
		context.Response.ContentType = "text/html; charset=utf-8";
		string body = "<!DOCTYPE html>\n<html lang=\"en\"><head>\n<meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>Fika Fixes - login</title>\n<style>\n  :root{--bg:#0b0d10;--panel:#12151a;--card:#14181e;--line:#232830;--line2:#2d333d;--text:#e9ebee;--muted:#8d95a3;--dim:#6b7382;--accent:#f2a33c;--accent2:#e8832a;--err:#ff6b6b;}\n  *{box-sizing:border-box}\n  body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:radial-gradient(1200px 700px at 30% -10%,#1a2029,#0b0d10 60%);color:var(--text);font:14px/1.5 \"Segoe UI\",system-ui,sans-serif;padding:20px}\n  .card{width:340px;max-width:100%;background:var(--card);border:1px solid var(--line);border-radius:14px;padding:26px 26px 22px;box-shadow:0 18px 50px rgba(0,0,0,.5)}\n  .logo{display:flex;align-items:center;gap:12px;margin:0 0 18px}\n  .logo .dot{width:36px;height:36px;border-radius:9px;background:linear-gradient(135deg,var(--accent),var(--accent2));display:flex;align-items:center;justify-content:center;font-weight:700;color:#1b1204}\n  .logo .t{font-size:15px;font-weight:600}\n  .logo .t b{color:var(--accent);font-weight:700}\n  .logo .t small{display:block;color:var(--dim);font-size:11.5px;font-weight:400}\n  label{display:block;color:var(--muted);font-size:12px;margin:14px 0 6px}\n  input{width:100%;padding:10px 12px;border-radius:9px;border:1px solid var(--line2);background:#0f1217;color:var(--text);font:14px inherit;outline:none}\n  input:focus{border-color:var(--accent)}\n  button{width:100%;margin-top:20px;padding:11px;border:0;border-radius:9px;background:linear-gradient(135deg,var(--accent),var(--accent2));color:#1b1204;font-weight:700;font:600 14px \"Segoe UI\",sans-serif;cursor:pointer}\n  button:disabled{opacity:.6;cursor:default}\n  .err{display:none;margin-top:14px;color:var(--err);font-size:12.5px;text-align:center}\n  .hint{margin-top:18px;color:var(--dim);font-size:11.5px;text-align:center}\n  .hint code{color:var(--muted)}\n</style></head>\n<body>\n<div class=\"card\">\n  <div class=\"logo\"><div class=\"dot\">F</div><div class=\"t\">Fika&nbsp;Fixes <b>&middot; admin</b><small>edit the server's live config</small></div></div>\n  <form id=\"login\" autocomplete=\"on\">\n    <label for=\"u\">Username</label><input id=\"u\" name=\"username\" autocomplete=\"username\" autofocus>\n    <label for=\"p\">Password</label><input id=\"p\" name=\"password\" type=\"password\" autocomplete=\"current-password\">\n    <button id=\"go\" type=\"submit\">Sign in</button>\n    <div class=\"err\" id=\"err\"></div>\n  </form>\n  <div class=\"hint\">Credentials live in <code>config/webadmin.json</code> next to the server mod.</div>\n</div>\n<script>\nconst $=s=>document.querySelector(s);\n$('#login').addEventListener('submit',async e=>{\n  e.preventDefault();\n  const btn=$('#go'); btn.disabled=true;\n  const err=$('#err'); err.style.display='none';\n  try{\n    const r=await fetch('/fika-fixes/api/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({username:$('#u').value,password:$('#p').value})});\n    if(r.ok){location.href='/fika-fixes';return;}\n    const j=await r.json().catch(()=>({}));\n    err.textContent=(j&&j.error)||'wrong username or password'; err.style.display='block';\n  }catch(x){err.textContent='could not reach the server';err.style.display='block';}\n  btn.disabled=false;\n});\n</script>\n</body></html>";
		await context.Response.WriteAsync(body);
	}
}
