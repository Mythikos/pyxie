using Pyxie.Data.Colors;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Transfer;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Transfer.Files;

/// <summary>A version 6 settings file, as a Pyxie that writes version 6 exports it, keeps importing into every later Pyxie. The fixture is frozen: never edit it to make a test pass. Version 6 is from before there were challengers, so it reads as settings that say nothing about them.</summary>
public sealed class SettingsFileVersion6CompatibilityTests
{
	private const string Version6Fixture = """
		{
		  "format": "pyxie.project-settings",
		  "version": 6,
		  "agents": [
		    {
		      "authentication": "account",
		      "name": "Claude",
		      "harness": "claudeCode",
		      "command": "claude",
		      "arguments": "-p --dangerously-skip-permissions --name \"{CARD_NAME}\"",
		      "canWork": true,
		      "canReview": true,
		      "canMerge": false
		    },
		    {
		      "authentication": "account",
		      "name": "Codex",
		      "harness": "codex",
		      "command": "codex",
		      "arguments": "exec --yolo -c 'model_reasoning_effort=high'",
		      "canWork": true,
		      "canReview": false,
		      "canMerge": true
		    },
		    {
		      "authentication": "apiKey",
		      "name": "DeepSeek",
		      "harness": "deepSeek",
		      "command": "dsh",
		      "arguments": "--profile headless",
		      "canWork": false,
		      "canReview": true,
		      "canMerge": false
		    },
		    {
		      "authentication": "apiKey",
		      "name": "Antigravity",
		      "harness": "antigravity",
		      "command": "agy",
		      "arguments": "--dangerously-skip-permissions",
		      "canWork": true,
		      "canReview": false,
		      "canMerge": false
		    },
		    {
		      "authentication": "none",
		      "name": "Script <local>",
		      "harness": "other",
		      "command": "/usr/local/bin/agent",
		      "arguments": "",
		      "canWork": false,
		      "canReview": false,
		      "canMerge": false
		    }
		  ],
		  "gates": [
		    {
		      "name": "Build",
		      "command": "dotnet",
		      "arguments": "build -warnaserror",
		      "timeoutMinutes": 30,
		      "enabled": true
		    },
		    {
		      "name": "Tests",
		      "command": "sh",
		      "arguments": "-c 'dotnet test && echo done'",
		      "timeoutMinutes": 45,
		      "enabled": true
		    },
		    {
		      "name": "Lint",
		      "command": "npm",
		      "arguments": "run lint",
		      "timeoutMinutes": 5,
		      "enabled": false
		    }
		  ],
		  "categories": [
		    {
		      "name": "Bug",
		      "color": "#FBE9EC"
		    },
		    {
		      "name": "Feature",
		      "color": "#EAF3E2"
		    },
		    {
		      "name": "Idée",
		      "color": "#1F3A93"
		    }
		  ],
		  "sandbox": {
		    "dockerfile": "ARG PYXIE_BASE\nFROM ${PYXIE_BASE}\nRUN apt-get update && apt-get install -y jq \\\n    && rm -rf /var/lib/apt/lists/*\n"
		  },
		  "instructions": {
		    "worker": "Implement it\n",
		    "reviewer": "Inspect it\r\n"
		  }
		}

		""";

	private static readonly ProjectSettings s_version6Settings = new(
		[
			new AgentInput("Claude", HarnessKind.ClaudeCode, "claude", "-p --dangerously-skip-permissions --name \"{CARD_NAME}\"", CanWork: true, CanReview: true, CanMerge: false),
			new AgentInput("Codex", HarnessKind.Codex, "codex", "exec --yolo -c 'model_reasoning_effort=high'", CanWork: true, CanReview: false, CanMerge: true),
			new AgentInput("DeepSeek", HarnessKind.DeepSeek, "dsh", "--profile headless", CanWork: false, CanReview: true, CanMerge: false) { Authentication = AgentAuthentication.ApiKey },
			new AgentInput("Antigravity", HarnessKind.Antigravity, "agy", "--dangerously-skip-permissions", CanWork: true, CanReview: false, CanMerge: false) { Authentication = AgentAuthentication.ApiKey },
			new AgentInput("Script <local>", HarnessKind.Other, "/usr/local/bin/agent", "", CanWork: false, CanReview: false, CanMerge: false),
		],
		[
			new GateInput("Build", "dotnet", "build -warnaserror", 30, IsEnabled: true),
			new GateInput("Tests", "sh", "-c 'dotnet test && echo done'", 45, IsEnabled: true),
			new GateInput("Lint", "npm", "run lint", 5, IsEnabled: false),
		],
		[
			new CategoryInput("Bug", HexColor.Parse("#fbe9ec")),
			new CategoryInput("Feature", CategoryColors.Green),
			new CategoryInput("Idée", new HexColor(0x1F, 0x3A, 0x93)),
		],
		new SandboxSettingsInput("ARG PYXIE_BASE\nFROM ${PYXIE_BASE}\nRUN apt-get update && apt-get install -y jq \\\n    && rm -rf /var/lib/apt/lists/*\n"),
		new InstructionTemplates("Implement it\n", "Inspect it\r\n", InstructionTemplates.Default.Challenger));

	[Fact]
	public void Read_OfTheVersion6Fixture_GivesItsSettingsAndSaysNothingAboutChallenging()
	{
		ProjectSettings read = ResultAssert.Succeeded(SettingsFileText.Read(Version6Fixture));

		SettingsFileAssert.Same(s_version6Settings, read);
		Assert.False(read.StatesChallenging, "A version 6 file says nothing about challenging, so an import of it must keep the project's challenger.");
	}

	[Fact]
	public void Read_OfAVersion6FileThatNamesAChallenger_IsRefused()
	{
		string withRole = Version6Fixture.Replace("\"canMerge\": true", "\"canMerge\": true, \"canChallenge\": true", StringComparison.Ordinal);
		string withBriefing = Version6Fixture.Replace("\"worker\":", "\"challenger\": \"Break it.\", \"worker\":", StringComparison.Ordinal);

		Assert.Contains("does not match file version 6 at agents[1].canChallenge", ResultAssert.Failed(SettingsFileText.Read(withRole)), StringComparison.Ordinal);
		Assert.Contains("does not match file version 6 at instructions.challenger", ResultAssert.Failed(SettingsFileText.Read(withBriefing)), StringComparison.Ordinal);
	}
}
