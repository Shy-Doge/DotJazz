using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace DotJazz.Blazor.Sections;

/// <summary>
/// Screen panel module: OLED specs, image upload (wired only) and clock sync,
/// plus the upload modal. Owns its file/preview/progress state; progress and
/// errors come from the session and re-render through Session.Changed.
/// </summary>
public partial class ScreenPanel : IDisposable
{
    // GIF modal state
    private bool _showGifModal;
    private string? _gifFileName;
    private long _gifSizeBytes;
    private byte[]? _gifData;   // file bytes captured during OnChange (see OnGifFileSelected)
    private string? _gifReadError;
    private string? _gifPreviewDataUri;

    // Clock sync
    private bool _syncingClock;

    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    public void Dispose() => Session.Changed -= OnSessionChanged;

    private void OnSessionChanged() => InvokeAsync(StateHasChanged);

    private void OpenGifModal()
    {
        _gifFileName = null;
        _gifData = null;
        _gifReadError = null;
        _gifPreviewDataUri = null;
        _showGifModal = true;
    }

    private void CloseGifModal()
    {
        if (Session.GifUploadProgress is not null) return; // don't allow closing mid-upload
        _showGifModal = false;
    }

    private async Task OnGifFileSelected(InputFileChangeEventArgs e)
    {
        // Read the bytes FIRST. Blazor keeps the JS file registry on the
        // <InputFile> element itself, and setting _gifFileName re-renders the
        // modal, unmounting that element — any OpenReadStream after that hits
        // a null element ("_blazorFilesById of null").
        byte[]? data = null;
        _gifReadError = null;
        try
        {
            await using var stream = e.File.OpenReadStream(maxAllowedSize: 20 * 1024 * 1024);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            data = ms.ToArray();
        }
        catch (Exception ex)
        {
            _gifReadError = $"Could not read {e.File.Name}: {ex.Message}";
            Console.Error.WriteLine($"Image read failed: {ex}");
        }

        _gifData = data;
        _gifFileName = data is null ? null : e.File.Name;   // keep dropzone for retry on failure
        _gifSizeBytes = e.File.Size;
        _gifPreviewDataUri = data is null ? null : $"data:{ImageMime(data)};base64,{Convert.ToBase64String(data)}";
    }

    // The preview is a data: URI, so it needs the real type — hardcoding
    // image/gif (as this used to) leaves PNG/JPEG/WebP picks blank. Sniffed from
    // the magic bytes rather than e.File.ContentType, which browsers report as
    // empty for extensions they don't recognise.
    private static string ImageMime(byte[] data) => data switch
    {
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x47, 0x49, 0x46, ..] => "image/gif",
        [0x42, 0x4D, ..] => "image/bmp",
        [0x52, 0x49, 0x46, 0x46, .., 0x57, 0x45, 0x42, 0x50] => "image/webp",
        _ => "image/png",
    };

    private async Task ConfirmGifUpload()
    {
        if (_gifData is null || _gifFileName is null) return;
        await Session.UploadGifAsync(new MemoryStream(_gifData), _gifFileName);
        if (Session.LastError is null)
            _showGifModal = false;
    }

    private async Task OnSyncClockClick()
    {
        _syncingClock = true;
        await Session.SyncClockAsync();
        _syncingClock = false;
    }
}
