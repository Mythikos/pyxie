using Pyxie.Data.Colors;
using Pyxie.Data.Instructions;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Transfer;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services;

public sealed class SettingsTransferIncomingRevisionTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[InlineData(TransferSection.Agents)]
	[InlineData(TransferSection.Gates)]
	[InlineData(TransferSection.Categories)]
	[InlineData(TransferSection.Sandbox)]
	[InlineData(TransferSection.Instructions)]
	public async Task ImportRefusesDifferentIncomingValuesWithIdenticalPreviewLabels(TransferSection changed)
	{
		await using TestDatabase database = new();
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings reviewed = File("first");
		ProjectSettings replacement = File("second");
		SettingsImportPreview shown = await SettingsTransferServiceTestData.PreviewAsync(service, reviewed);
		SettingsImportPreview now = await SettingsTransferServiceTestData.PreviewAsync(service, replacement);
		SectionPreview oldSection = Assert.Single(shown.Sections, section => section.Section == changed);
		SectionPreview newSection = Assert.Single(now.Sections, section => section.Section == changed);
		Assert.True(oldSection.Changes.HasChanges && oldSection.Changes.SameAs(newSection.Changes));
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		Assert.Contains("changed", ResultAssert.Failed(await service.ImportAsync(replacement, shown, SettingsTransferServiceTestData.Only(changed), Token)), StringComparison.Ordinal);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
	}

	[Fact]
	public async Task ImportAcceptsTheReviewedSectionWhenOnlyAnUnselectedFileSectionChanged()
	{
		await using TestDatabase database = new();
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings reviewed = File("first");
		SettingsImportPreview shown = await SettingsTransferServiceTestData.PreviewAsync(service, reviewed);
		ProjectSettings replacement = File("second") with { Instructions = reviewed.Instructions };
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		ResultAssert.Succeeded(await service.ImportAsync(replacement, shown, SettingsTransferServiceTestData.Only(TransferSection.Instructions), Token));

		SettingsTransferServiceState after = await SettingsTransferServiceState.ReadAsync(database);
		Assert.Equal(reviewed.Instructions, after.Instructions.Templates);
		foreach (TransferSection section in reviewed.Sections.Where(section => section != TransferSection.Instructions))
		{
			before.AssertUnchanged(section, after);
		}
	}

	private static ProjectSettings File(string value)
	{
		return new ProjectSettings(
			[SettingsTransferServiceTestData.Agent("Builder", arguments: value)],
			[new GateInput("Tests", "check", value, 10, true)],
			[new CategoryInput("Research", HexColor.Parse(value == "first" ? "#112233" : "#445566"))],
			new SandboxSettingsInput(SettingsTransferServiceTestData.Dockerfile("RUN echo " + value)),
			InstructionTemplates.Default with { Worker = value });
	}
}
