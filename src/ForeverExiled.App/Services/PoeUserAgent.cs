using System.Net.Mail;

namespace ForeverExiled.App.Services;

/// <summary>Builds the public app-identifying User-Agent only after a valid contact email is saved.</summary>
public sealed class PoeUserAgent
{
    private string _contactEmail = string.Empty;

    public bool HasValidContactEmail => Volatile.Read(ref _contactEmail).Length > 0;

    public string Header
    {
        get
        {
            var contact = Volatile.Read(ref _contactEmail);
            return contact.Length == 0
                ? string.Empty
                : "OAuth ForeverExiled/1.0.0 (contact: " + contact + ")";
        }
    }

    public void UpdateContact(string? contact)
    {
        var value = contact?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.Length > 200 || value.Contains('\r') || value.Contains('\n') ||
            !MailAddress.TryCreate(value, out var parsed) || parsed is null ||
            !string.Equals(parsed.Address, value, StringComparison.OrdinalIgnoreCase))
        {
            value = string.Empty;
        }

        Volatile.Write(ref _contactEmail, value);
    }
}
