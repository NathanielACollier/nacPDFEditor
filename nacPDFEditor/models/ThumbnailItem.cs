using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;

namespace nacPDFEditor.models;

public class ThumbnailItem : INotifyPropertyChanged
{
    private Bitmap? _image;
    private string? _label;

    public int PageIndex { get; }

    public Bitmap? Image
    {
        get { return _image; }
        set { SetIfChanged(ref _image, value); }
    }

    public string? Label
    {
        get { return _label; }
        set { SetIfChanged(ref _label, value); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ThumbnailItem(int pageIndex)
    {
        PageIndex = pageIndex;
    }

    private void SetIfChanged<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
