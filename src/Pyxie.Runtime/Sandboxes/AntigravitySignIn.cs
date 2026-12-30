using System.Text.Json;

using Pyxie.Runtime.Processes;

namespace Pyxie.Runtime.Sandboxes;

/// <summary>Signs the Antigravity CLI in for a round. The CLI reads its sign-in and settings only from its folder in the user's home, and uses an API key only when its settings select the Gemini provider, so every round rewrites both and leaves nothing of the other method behind.</summary>
internal static class AntigravitySignIn
{
	internal const string ApiKeyVariable = "GEMINI_API_KEY";
	private const string Home = "/home/node/.gemini/antigravity-cli";
	private const string AccountFile = $"{Home}/antigravity-oauth-token-unified";

	// An empty file that tells the CLI the account sign-in is in AccountFile; without it the CLI looks for the sign-in older versions made.
	private const string AccountMarker = $"{AccountFile}-session";
	private const string KeyFile = $"/pyxie/auth/antigravity-api/{ApiKeyVariable}";
	private const string KeySettings = """{"modelProvider":"gemini"}""";

	/// <summary>Gets the sign-in for a round that uses a Gemini API key.</summary>
	/// <param name="path">The key file on the machine.</param>
	internal static SandboxSignIn ApiKey(string path)
	{
		return SandboxCredential.ReadKey(path) is string key
			? Create(key, KeyFile, $"{Home}/settings.json", KeySettings, new Dictionary<string, string> { ["PYXIE_AUTH"] = ApiKeyVariable, ["PYXIE_KEY_FILE"] = KeyFile })
			: SandboxSignIn.Missing($"Save your Gemini API key in {path}.");
	}

	/// <summary>Gets the sign-in for a round that uses a Google account.</summary>
	/// <param name="path">The sign-in file on the machine.</param>
	internal static SandboxSignIn Account(string path)
	{
		return ReadAccount(path) is string account
			? Create(account, AccountFile, AccountMarker, string.Empty, new Dictionary<string, string> { ["PYXIE_AUTH"] = "antigravity-account" })
			: SandboxSignIn.Missing($"{AccountInstruction} Pyxie needs it in {path}.");
	}

	/// <summary>How a person makes the account sign-in. The CLI keeps it in the system keyring where there is one, and in a file only where there is none, as in a container.</summary>
	internal const string AccountInstruction = "Run agy login --no-browser in Pyxie's base image and keep the sign-in file it writes (docs/sandboxing.md).";

	/// <summary>Reads the sign-in the CLI wrote. Its content is the CLI's own and is handed on as it is; only a file that cannot be one is refused.</summary>
	internal static string? ReadAccount(string path)
	{
		try
		{
			string content = File.ReadAllText(path);
			using JsonDocument document = JsonDocument.Parse(content);
			return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.EnumerateObject().Any() ? content : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	private static SandboxSignIn Create(string credential, string file, string companion, string companionContent, Dictionary<string, string> environment)
	{
		// Links left by a prior round are removed rather than followed. All arguments are Pyxie constants; the credential travels on stdin.
		const string install = """
			set -eu
			umask 077
			for folder in "$(dirname "$1")" "$1"; do
				if [ -L "$folder" ]; then rm -f -- "$folder"; fi
			done
			mkdir -p -- "$1" "$(dirname "$2")"
			rm -f -- "$1"/antigravity-oauth-token* "$1/settings.json" "$2"
			cat > "$2"
			printf '%s' "$4" > "$3"
			""";

		return new SandboxSignIn([], [], environment, null)
		{
			PrepareAsync = async (sandbox, cancellationToken) =>
			{
				ProcessResult result = await sandbox.RunAsync(new SandboxCommand("sh", ["-c", install, "sh", Home, file, companion, companionContent], sandbox.WorkPath) { StandardInput = credential }, cancellationToken);
				if (!result.Succeeded)
				{
					throw new SandboxException("The sandbox could not prepare the Antigravity sign-in.");
				}
			},
		};
	}
}
