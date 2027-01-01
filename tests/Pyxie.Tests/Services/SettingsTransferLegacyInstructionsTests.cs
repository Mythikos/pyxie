using Pyxie.Data.Instructions;
using Pyxie.Data.Services;
using Pyxie.Data.Transfer;
using Pyxie.Data.Transfer.Files;
using Pyxie.Tests.Support;
using Pyxie.Tests.Transfer.Files;

using Xunit;

namespace Pyxie.Tests.Services;

public sealed class SettingsTransferLegacyInstructionsTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task AVersion4ImportTransfersOnlyTheTwoBriefings()
	{
		await using TestDatabase database = new();
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings legacy = ResultAssert.Succeeded(SettingsFileText.Read("""
			{"format":"pyxie.project-settings","version":4,"instructions":{"worker":"Implement {CARD_NAME}.\n","reviewer":"Check {CARD_NAME}.\r\n","workerLaunch":"Old work message.","reviewerLaunch":"Old review message."}}
			"""));

		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(service, legacy, SettingsTransferServiceTestData.Only(TransferSection.Instructions)));

		ProjectSettings exported = await SettingsTransferServiceTestData.ExportAsync(service);
		InstructionTemplates expected = new("Implement {CARD_NAME}.\n", "Check {CARD_NAME}.\r\n", InstructionTemplates.Default.Challenger);
		Assert.Equal(expected, exported.Instructions);
		Assert.Equal(expected, ResultAssert.Succeeded(SettingsFileReader.Read(SettingsFileWriter.Write(exported))).Instructions);
	}

	[Fact]
	public async Task AVersion4RoleWithOnlyALaunchMessageLeavesTheOtherSectionsImportable()
	{
		await using TestDatabase database = new();
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings legacy = ResultAssert.Succeeded(SettingsFileText.Read("""
			{"format":"pyxie.project-settings","version":4,"categories":[{"name":"Research","color":"#123456"}],"instructions":{"worker":"","reviewer":"Review it.","workerLaunch":"Old work message.","reviewerLaunch":""}}
			"""));

		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, legacy);
		Assert.False(Assert.Single(preview.Sections, section => section.Section == TransferSection.Instructions).CanImport);
		Assert.True(Assert.Single(preview.Sections, section => section.Section == TransferSection.Categories).CanImport);
		ResultAssert.Failed(await service.ImportAsync(legacy, preview, legacy.Sections.ToHashSet(), Token));

		ResultAssert.Succeeded(await service.ImportAsync(legacy, preview, SettingsTransferServiceTestData.Only(TransferSection.Categories), Token));
		ProjectSettings exported = await SettingsTransferServiceTestData.ExportAsync(service);
		Assert.Equal("Research", Assert.Single(exported.Categories ?? []).Name);
		Assert.Equal(InstructionTemplates.Default, exported.Instructions);
	}
}
