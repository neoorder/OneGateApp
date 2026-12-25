using CommunityToolkit.Maui;
using Microsoft.Maui.Graphics;
using NeoOrder.OneGate.Controls.Views;
using NeoOrder.OneGate.Controls.Views.Validation;
using Xunit;

namespace OneGateApp.RegressionTests;

public class ValidationMessageTests
{
    static ValidationMessage RequiredFor(object input, bool allowWhiteSpace = false)
    {
        var app = Application.Current ?? new Application();
        app.Resources["Danger"] = new AppThemeColor { Light = Colors.Red, Dark = Colors.Red };
        return new ValidationMessage
        {
            Target = input,
            Validators = { new Required { AllowWhiteSpace = allowWhiteSpace } }
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CorrectingVisibleRequiredErrorsDoesNotSubmitOrRunOtherRules(bool multiline)
    {
        InputView input = multiline ? new Editor() : new Entry();
        var message = RequiredFor(input);
        var custom = new Custom();
        int checks = 0;
        custom.Validate += (_, e) => { checks++; e.IsValid = false; };
        message.Validators.Add(custom);

        input.Text = " ";
        Assert.False(message.IsVisible);
        Assert.False(message.Validate());
        input.Text = "  ";
        Assert.True(message.IsVisible);
        input.Text = "Wallet";
        Assert.False(message.IsVisible);
        Assert.Equal(0, checks);

        Assert.False(message.Validate());
        input.Text = "Another name";
        Assert.True(message.IsVisible);
        Assert.Equal(1, checks);
    }

    [Fact]
    public void TheRequiredRuleDeterminesWhetherSpacesAreAccepted()
    {
        var input = new Entry();
        var message = RequiredFor(input, allowWhiteSpace: true);
        Assert.False(message.Validate());
        input.Text = " ";
        Assert.False(message.IsVisible);
        Assert.True(message.Validate());
    }

    [Fact]
    public void AManualErrorReplacesTheRequiredError()
    {
        var input = new Entry();
        var message = RequiredFor(input);
        Assert.False(message.Validate());
        message.SetError("Other error");
        input.Text = "Wallet";
        Assert.True(message.IsVisible);
        Assert.Equal("Other error", message.Text);
    }

    [Fact]
    public void PreviousInputCannotClearTheCurrentError()
    {
        var first = new Entry();
        var message = RequiredFor(first);
        Assert.False(message.Validate());
        var second = new Editor();
        message.Target = second;
        Assert.False(message.Validate());
        first.Text = "First";
        Assert.True(message.IsVisible);
        second.Text = "Second";
        Assert.False(message.IsVisible);
    }

    [Fact]
    public void AnInvalidBoundValueStillRevalidatesWhenTheBindingChanges()
    {
        var message = RequiredFor("");
        Assert.False(message.Validate());
        message.Target = "  ";
        Assert.True(message.IsVisible);
        message.Target = "value";
        Assert.False(message.IsVisible);
    }

    [Fact]
    public void OnlyTheCurrentInputRunsCompletionRules()
    {
        var first = new Entry();
        var second = new Editor { Text = "name" };
        var message = RequiredFor(first);
        int checks = 0;
        var custom = new Custom();
        custom.Validate += (_, _) => checks++;
        message.Validators.Add(custom);
        message.Target = second;

        first.SendCompleted();
        Assert.Equal(0, checks);
        second.SendCompleted();
        Assert.Equal(1, checks);
    }
}
