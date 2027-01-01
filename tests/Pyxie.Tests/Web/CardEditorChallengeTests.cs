using System.Net;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Components;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence.Configuration;
using Pyxie.Data.Services;
using Pyxie.Tests.Support;
using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Board.Models;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>The card dialog offers the challenge setting only in a project with a challenger, starting a new card on the project's default and a stored card on what it holds.</summary>
public sealed class CardEditorChallengeTests
{
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Open_OffersTheChallengeOnlyWhenTheProjectHasAChallenger(bool hasChallenger)
	{
		await using TestDatabase database = new();
		await TestData.AddAgentAsync(database, "Breaker", canWork: true, canReview: true, canChallenge: hasChallenger);
		await using CardDialog dialog = await CardDialog.OpenAsync(database);

		Assert.Equal(hasChallenger, OffersChallenge(await dialog.Editor.HtmlAsync()));
	}

	[Fact]
	public async Task Open_ANewCard_PreselectsTheChallengersChoice()
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		await using CardDialog dialog = await CardDialog.OpenAsync(database);

		string html = await dialog.Editor.HtmlAsync();

		Assert.Matches(@"(?s)>Challenge</label>.*?class=""ant-select-selection-item""[^>]*>\s*Challenger's choice\s*<", WebUtility.HtmlDecode(html));
	}

	[Fact]
	public async Task Open_ACardMadeBeforeTheProjectHadAChallenger_ShowsNeverAndSavingKeepsIt()
	{
		await using TestDatabase database = new();
		WorkCard card = await TestData.AddCardAsync(database, "Fix the login");
		await AddChallengerAsync(database);
		await using CardDialog dialog = await CardDialog.OpenAsync(database, card.Id);
		Assert.Equal(CardChallenge.Never, dialog.Form().ShownChallenge);

		await dialog.Editor.ClickAsync("SaveAsync");

		Assert.Equal(1, dialog.Changes);
		Assert.Equal(CardChallenge.Never, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
	}

	[Theory]
	[InlineData(null, CardChallenge.ChallengersChoice)]
	[InlineData(CardChallenge.Never, CardChallenge.Never)]
	[InlineData(CardChallenge.Always, CardChallenge.Always)]
	public async Task Save_CreatesACardWithTheChallengeShown(CardChallenge? chosen, CardChallenge expected)
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		await using CardDialog dialog = await CardDialog.OpenAsync(database);
		await FillAsync(database, dialog);
		dialog.Form().Challenge = chosen;

		await dialog.Editor.ClickAsync("SaveAsync");

		Assert.Equal(expected, Assert.Single(await TestData.ReadLaneAsync(database, CardLane.Queue)).Challenge);
	}

	[Fact]
	public async Task Save_AfterTheProjectLostItsChallenger_ShowsTheRefusalAndSavesOnceTheFieldIsGone()
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		await using CardDialog dialog = await CardDialog.OpenAsync(database);
		await FillAsync(database, dialog);
		dialog.Form().Challenge = CardChallenge.Always;
		AgentService agents = new(database.ContextFactory, database.Clock);
		ResultAssert.Succeeded(await agents.SetChallengerAsync(null, TestContext.Current.CancellationToken));

		await dialog.Editor.ClickAsync("SaveAsync");

		Assert.Empty(await TestData.ReadLaneAsync(database, CardLane.Queue));
		Assert.Contains("field-error", await dialog.Editor.HtmlAsync(), StringComparison.Ordinal);
		Assert.Equal(1, dialog.Changes);

		// The announced change makes the board read the agents again and hand them to the dialog.
		IReadOnlyList<Agent> stored = await agents.ListAsync(TestContext.Current.CancellationToken);
		await dialog.Editor.RunAsync(editor => editor.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(editor.Agents)] = stored })));
		await dialog.Editor.ClickAsync("SaveAsync");

		Assert.Equal(CardChallenge.Never, Assert.Single(await TestData.ReadLaneAsync(database, CardLane.Queue)).Challenge);
	}

	[Fact]
	public async Task Retry_AfterOnlyTheChallengeChanged_SavesItAndResumesWhereTheCardStopped()
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Fix the login", state: CardState.Error, attempt: 1, resumeRound: RoundKind.Challenge, challenge: CardChallenge.Always);
		await using CardDialog dialog = await CardDialog.OpenAsync(database, card.Id);
		dialog.Form().Challenge = CardChallenge.Never;

		await dialog.Editor.ClickAsync("RetryAsync");

		WorkCard stored = (await TestData.FindCardAsync(database, card.Id))!;
		Assert.Equal((CardState.Ready, CardChallenge.Never, RoundKind.Challenge), (stored.State, stored.Challenge, stored.ResumeRound));
	}

	[Theory]
	[InlineData(CardLane.Challenge, true, CardChallenge.Never, "Never")]
	[InlineData(CardLane.Challenge, true, CardChallenge.Always, "Always")]
	[InlineData(CardLane.Complete, false, CardChallenge.Always, "Always")]
	[InlineData(CardLane.Complete, false, CardChallenge.Never, null)]
	public async Task Open_ACardForReviewOnly_ShowsItsSettingAsText(CardLane lane, bool hasChallenger, CardChallenge challenge, string? expected)
	{
		await using TestDatabase database = new();
		await TestData.AddAgentAsync(database, "Breaker", canWork: true, canReview: true, canChallenge: hasChallenger);
		WorkCard card = await TestData.AddCardAsync(database, "Fix the login", lane, attempt: 1, challenge: challenge);
		await using CardDialog dialog = await CardDialog.OpenAsync(database, card.Id);

		string html = await dialog.Editor.HtmlAsync();

		Assert.Equal(expected is not null, OffersChallenge(html));
		Assert.DoesNotContain("ant-select", html, StringComparison.Ordinal);
		if (expected is not null)
		{
			Assert.Matches($@">Challenge</label>.*?<input[^>]*\breadonly\b[^>]*value=""{expected}""", html);
		}
	}

	private static bool OffersChallenge(string html) => Regex.IsMatch(html, "<label[^>]*>Challenge</label>");

	private static Task<Agent> AddChallengerAsync(TestDatabase database)
	{
		return TestData.AddAgentAsync(database, "Breaker", canWork: false, canReview: false, canChallenge: true);
	}

	private static async Task FillAsync(TestDatabase database, CardDialog dialog)
	{
		Agent worker = await TestData.EnsureDefaultAgentAsync(database);
		CardFormModel form = dialog.Form();
		form.Name = "Fix the login";
		form.Description = "Users cannot sign in.";
		form.CategoryId = PyxieSeedData.FeatureCategoryId;
		form.WorkerAgentId = worker.Id;
	}
}
