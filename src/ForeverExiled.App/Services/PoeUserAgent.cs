using System.Net.Mail;

namespace ForeverExiled.App.Services;

/// <summary>Builds the public app-identifying User-Agent without ever treating it as authentication.</summary>
public sealed class PoeUserAgent
{
    private const string RepositoryContact = "https://github.com/SendHelpOrGG/Forever_Exiled";
    private string _contact = RepositoryContact;

    public string Header => "OAuth ForeverExiled/1.0.0 (contact: " + Volatile.Read(ref _contact) + ")";

    public void UpdateContact(string? contact)
    {
        var value = contact?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.Length > 200 || value.Contains('\r') || value.Contains('\n') ||
            !MailAddress.TryCreate(value, out var parsed) || parsed is null ||
            !string.Equals(parsed.Address, value, StringComparison.OrdinalIgnoreCase))
        {
            value = RepositoryContact;
        }

        Volatile.Write(ref _contact, value);
    }
}
