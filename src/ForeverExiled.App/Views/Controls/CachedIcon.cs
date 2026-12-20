using ForeverExiled.App.Services;
using Microsoft.Maui.Controls;

namespace ForeverExiled.App.Views.Controls;

/// <summary>
/// An Economy icon whose URL is resolved through the app's durable disk cache. Non-URL values remain
/// ordinary packaged MAUI image assets, such as the local Equipment category illustration.
/// </summary>
public sealed class CachedIcon : Image
{
    public static readonly BindableProperty ImageUrlProperty = BindableProperty.Create(
        nameof(ImageUrl),
        typeof(string),
        typeof(CachedIcon),
        string.Empty,
        propertyChanged: (bindable, _, _) => ((CachedIcon)bindable).RefreshSource());

    public string ImageUrl
    {
        get => (string?)GetValue(ImageUrlProperty) ?? string.Empty;
        set => SetValue(ImageUrlProperty, value);
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        RefreshSource();
    }

    private void RefreshSource()
    {
        var value = ImageUrl.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            Source = null;
            return;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            var cache = Handler?.MauiContext?.Services.GetService(typeof(IconImageCache)) as IconImageCache;
            // A remote icon stays unset until the handler can resolve the registered cache. This
            // prevents a first-load MAUI URI request racing the disk-cache request.
            Source = cache?.CreateImageSource(uri);
            return;
        }

        Source = ImageSource.FromFile(value);
    }
}
