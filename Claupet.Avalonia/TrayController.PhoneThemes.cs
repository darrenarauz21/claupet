namespace Claupet;

/// <summary>Los temas en los teléfonos vinculados (PhoneThemes): se publican mientras alguno los mira, y solo si cambiaron.</summary>
sealed partial class TrayController
{
    PhoneThemes? _phoneThemes;
    PhoneThemes PhoneThemes => _phoneThemes ??= new PhoneThemes(_settings,
        wish => _ = CreateThemeAsync(wish.Text, wish.Choice, wish.Message), () => _themeCancel?.Cancel(), DeleteTheme, RenameTheme);

    bool _galleryWatched, _makerWatched;
    string? _phoneGallery, _phoneMaker;

    void WatchGallery(bool watched)
    {
        (_galleryWatched, _phoneGallery) = (watched, null);
        PublishThemes();
    }

    void WatchMaker(bool watched)
    {
        (_makerWatched, _phoneMaker) = (watched, null);
        PublishThemes();
        if (watched) _ = LoadAsync();

        // Los agentes salen ya; sus modelos, cuando los digan.
        async Task LoadAsync()
        {
            await PhoneThemes.LoadModelsAsync();
            PublishThemes();
        }
    }

    void PublishThemes()
    {
        if (_phoneLink is not { } link || !_settings.Phones) return;
        if (_galleryWatched && PhoneThemes.Gallery() is var gallery && gallery.ToJsonString() is var themes && themes != _phoneGallery)
        {
            _phoneGallery = themes;
            _ = SendAsync(link.PublishGalleryAsync(gallery));
        }
        if (_makerWatched && PhoneThemes.Maker(ExternalLabel(ExtensionSlots.Assistant)) is var maker && maker.ToJsonString() is var made && made != _phoneMaker)
        {
            _phoneMaker = made;
            _ = SendAsync(link.PublishMakerAsync(maker));
        }
    }
}
