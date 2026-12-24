using NeoOrder.OneGate.Properties;
using System.Text.RegularExpressions;

namespace NeoOrder.OneGate.Controls.Views.Validation;

public partial class EmailAddress : Validator
{
    public override bool Check(object? value) => value is string email && AddressPattern().IsMatch(email.Trim());

    public override string GetErrorMessage(string? title) => ErrorMessage ?? Strings.InvalidEmailAddress;

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();
}
