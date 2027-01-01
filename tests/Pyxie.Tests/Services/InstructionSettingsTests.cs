using Pyxie.Data.Entities;
using Pyxie.Data.Instructions;
using Pyxie.Data.Limits;
using Pyxie.Data.Services;
using Pyxie.Data.Transfer;
using Pyxie.Data.Transfer.Files;
using Pyxie.Tests.Support;
using Pyxie.Tests.Transfer.Files;

using Xunit;

namespace Pyxie.Tests.Services;

public sealed class InstructionSettingsTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task FirstSave_ReplacesDefaultsWithExactTextAndGuardsAgainstStaleSaves()
	{
		await using TestDatabase database = new();
		await using TestDatabase other = new();
		InstructionSettingsService editor = new(database.ContextFactory);
		InstructionSettings original = await editor.GetAsync(Token);
		Assert.Equal(new InstructionSettings(InstructionTemplates.Default, 0), original);

		InstructionTemplates authored = new("  line 1\r\nline 2\n", "Review independently. ", "Break it.\n");
		InstructionSettings saved = ResultAssert.Succeeded(await editor.SaveAsync(authored, original.Version, Token));
		Assert.Equal(new InstructionSettings(authored, 1), saved);
		Assert.Contains("changed elsewhere", ResultAssert.Failed(await editor.SaveAsync(InstructionTemplates.Default, original.Version, Token)), StringComparison.Ordinal);
		Assert.Equal(saved, await new InstructionSettingsService(database.ContextFactory).GetAsync(Token));
		Assert.Equal(original, await new InstructionSettingsService(other.ContextFactory).GetAsync(Token));
	}

	[Fact]
	public async Task InvalidRoleOrExcessiveText_IsRefusedByBothEditorAndImport()
	{
		await using TestDatabase database = new();
		InstructionSettingsService editor = new(database.ContextFactory);
		SettingsTransferService transfer = SettingsTransferServiceTestData.Create(database);
		foreach (InstructionTemplates invalid in new[]
		{
			new InstructionTemplates(" \r\n", "review", InstructionTemplates.Default.Challenger),
			new InstructionTemplates("work", "", InstructionTemplates.Default.Challenger),
			new InstructionTemplates("work", "review", " "),
			InstructionTemplates.Default with { Challenger = "{PREVIOUS_FINDINGS}" },
			InstructionTemplates.Default with { Worker = new string('x', PyxieLimits.MaxInstructionTemplateLength + 1) },
			InstructionTemplates.Default with { Reviewer = new string('x', PyxieLimits.MaxInstructionTemplateLength + 1) },
		})
		{
			string error = ResultAssert.Failed(await editor.SaveAsync(invalid, 0, Token));
			ProjectSettings file = new(null, null, null, null, invalid);
			SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(transfer, file);
			Assert.Contains(error, Assert.Single(preview.Sections).Problems);
			Assert.Contains(error, ResultAssert.Failed(await transfer.ImportAsync(file, preview, SettingsTransferServiceTestData.Only(TransferSection.Instructions), Token)), StringComparison.Ordinal);
		}

		Assert.Equal(0, (await editor.GetAsync(Token)).Version);
	}

	[Fact]
	public async Task Import_RejectsStalePreviewAndStaleEditorAndKeepsVersionOnANoOp()
	{
		await using TestDatabase database = new();
		InstructionSettingsService editor = new(database.ContextFactory);
		SettingsTransferService transfer = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = new(null, [], null, null, SettingsTransferServiceTestData.CustomInstructions);
		SettingsImportPreview stalePreview = await SettingsTransferServiceTestData.PreviewAsync(transfer, file);
		InstructionSettings saved = ResultAssert.Succeeded(await editor.SaveAsync(InstructionTemplates.Default with { Reviewer = "Use the tighter criteria." }, 0, Token));
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		Assert.Contains("changed", ResultAssert.Failed(await transfer.ImportAsync(file, stalePreview, file.Sections.ToHashSet(), Token)), StringComparison.Ordinal);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(transfer, file, file.Sections.ToHashSet()));
		Assert.Contains("changed elsewhere", ResultAssert.Failed(await editor.SaveAsync(saved.Templates, saved.Version, Token)), StringComparison.Ordinal);
		InstructionSettings imported = new(SettingsTransferServiceTestData.CustomInstructions, 2);
		Assert.Equal(imported, await editor.GetAsync(Token));

		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(transfer, file, file.Sections.ToHashSet()));
		Assert.Equal(imported, await editor.GetAsync(Token));
	}

	[Fact]
	public async Task Import_WhenInstructionWriteLosesARace_RollsBackOtherSections()
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeCommand("UPDATE");
		await using TestDatabase database = new(interceptor);
		SettingsTransferService transfer = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = new(null, [GateTestInput.Create("New gate")], null, null, SettingsTransferServiceTestData.CustomInstructions);
		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(transfer, file);
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);
		interceptor.Arm("""UPDATE "Instructions" SET "Version" = "Version" + 1""");

		Assert.Contains("changed", ResultAssert.Failed(await transfer.ImportAsync(file, preview, file.Sections.ToHashSet(), Token)), StringComparison.Ordinal);
		interceptor.AssertFired();
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	public async Task Import_OlderFileLeavesExistingInstructionsAndRevisionAlone(int version)
	{
		await using TestDatabase database = new();
		InstructionSettingsService editor = new(database.ContextFactory);
		InstructionSettings saved = ResultAssert.Succeeded(await editor.SaveAsync(SettingsTransferServiceTestData.CustomInstructions, 0, Token));
		SettingsTransferService transfer = SettingsTransferServiceTestData.Create(database);
		ProjectSettings old = ResultAssert.Succeeded(SettingsFileText.Read($$"""{"format":"pyxie.project-settings","version":{{version}},"gates":[]}"""));

		Assert.Null(old.Instructions);
		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(transfer, old, old.Sections.ToHashSet()));
		Assert.Equal(saved, await editor.GetAsync(Token));
		ProjectSettings exported = await SettingsTransferServiceTestData.ExportAsync(transfer);
		Assert.Equal(saved.Templates, ResultAssert.Succeeded(SettingsFileReader.Read(SettingsFileWriter.Write(exported))).Instructions);
	}
}
