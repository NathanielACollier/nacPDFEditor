using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using nac.Forms;
using nac.PDFUtilityLib.repositories;

namespace nacPDFEditor.repos;

public class ThumbnailStrip
{
    private const int ThumbnailWidth = 120;
    private const int ThumbnailHeight = 160;
    private const int ThumbnailStripHeight = 200;

    private readonly models.MainWindow _model;

    private readonly ListBox _listBox = new();
    private VirtualizingStackPanel? _panel;
    private readonly ObservableCollection<models.ThumbnailItem> _items = new();

    private PDFDocImageReader? _reader;
    private readonly object _readerLock = new();

    private readonly ConcurrentQueue<int> _pending = new();
    private volatile bool _rendering;
    private CancellationTokenSource _cts = new();
    private bool _suppressNav;
    private Avalonia.Threading.DispatcherTimer _scrollDebounce;

    public Action<int>? NavigateToPage { get; set; }

    public ThumbnailStrip(models.MainWindow model)
    {
        _model = model;

        _listBox.ItemsSource = _items;
        _listBox.ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel>(
            () =>
            {
                var panel = new VirtualizingStackPanel { Orientation = Orientation.Horizontal };
                _panel = panel;
                return panel;
            });
        _listBox.SelectionMode = Avalonia.Controls.SelectionMode.Single;
        _listBox.ItemTemplate = new FuncDataTemplate<object>((item, _nameScope) => BuildItemControl(item as models.ThumbnailItem));

        _listBox.SelectionChanged += (_s, _args) =>
        {
            if (_suppressNav)
            {
                return;
            }

            if (_listBox.SelectedItem is models.ThumbnailItem selected)
            {
                NavigateToPage?.Invoke(selected.PageIndex);
            }
        };

        // As virtualization recycles containers while the user scrolls, recompute
        // the visible window from the live scroll offset and drop stale requests,
        // so rendering follows the viewport instead of trailing behind it.
        _scrollDebounce = new Avalonia.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(80),
        };
        _scrollDebounce.Tick += (_s, _e) =>
        {
            _scrollDebounce.Stop();
            onScroll();
        };

        void restartDebounce()
        {
            _scrollDebounce.Stop();
            _scrollDebounce.Start();
        }

        _listBox.ContainerPrepared += (_s, _args) => restartDebounce();
        _listBox.ContainerIndexChanged += (_s, _args) => restartDebounce();
    }

    public void Load(byte[] pdfData)
    {
        cancelRendering();
        _cts = new CancellationTokenSource();

        lock (_readerLock)
        {
            _reader?.Dispose();
            _reader = new PDFDocImageReader(pdfData);
        }

        var token = _cts.Token;
        Dispatcher.UIThread.Post(() =>
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            int pageCount;
            lock (_readerLock)
            {
                pageCount = _reader.PageCount;
            }

            _items.Clear();
            for (int i = 0; i < pageCount; i++)
            {
                _items.Add(new models.ThumbnailItem(i) { Label = $"Page {i + 1}" });
            }

            // Start by rendering the first few so the strip isn't empty.
            for (int i = 0; i < Math.Min(pageCount, 5); i++)
            {
                requestPage(i);
            }
        }, DispatcherPriority.Loaded);
    }

    public void GoToCurrentPage(int pageIndex)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (pageIndex < 0 || pageIndex >= _items.Count)
            {
                return;
            }

            _suppressNav = true;
            _listBox.SelectedIndex = pageIndex;
            _listBox.ScrollIntoView(pageIndex);
            _suppressNav = false;
        });
    }

    private Control BuildItemControl(models.ThumbnailItem? item)
    {
        if (item == null)
        {
            return new TextBlock { Text = "(null)" };
        }

        var image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Source = item.Image,
        };

        var label = new TextBlock
        {
            Text = item.Label,
            FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Avalonia.Thickness(0, 2, 0, 0),
        };

        // The image arrives asynchronously, after the control is built, so watch
        // the item and push its values into the control when they change.
        item.PropertyChanged += (_s, _args) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (string.Equals(_args.PropertyName, nameof(models.ThumbnailItem.Image)))
                {
                    image.Source = item.Image;
                }
                else if (string.Equals(_args.PropertyName, nameof(models.ThumbnailItem.Label)))
                {
                    label.Text = item.Label;
                }
            });
        };

        var grid = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            },
        };
        grid.Children.Add(image);
        grid.Children.Add(label);

        var border = new Border
        {
            Width = ThumbnailWidth,
            Height = ThumbnailHeight,
            Margin = new Avalonia.Thickness(3),
            Padding = new Avalonia.Thickness(3),
            BorderThickness = new Avalonia.Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00)),
            Child = grid,
        };

        return border;
    }

    private void onScroll()
    {
        // Clear the pending queue and only enqueue items that are actually visible.
        // This prevents accumulating renders for pages we've scrolled past.
        _pending.Clear();

        if (_items.Count == 0)
        {
            return;
        }

        // Prefer the virtualizing panel's actual realized indices -- they are the
        // exact items the ListBox is showing, with no drift from estimated
        // offset/width math (which could miss the leading visible items).
        int firstVisible = 0;
        int lastVisible = Math.Min(_items.Count - 1, 4);

        if (_panel != null && _panel.FirstRealizedIndex >= 0 && _panel.LastRealizedIndex >= _panel.FirstRealizedIndex)
        {
            firstVisible = _panel.FirstRealizedIndex;
            lastVisible = _panel.LastRealizedIndex;
        }
        else
        {
            // Fallback: estimate from the scroll offset and viewport size.
            var scroll = _listBox.Scroll;
            if (scroll != null)
            {
                double offset = scroll.Offset.X; // horizontal scrolling
                double viewportWidth = scroll.Viewport.Width;
                double itemWidth = ThumbnailWidth + 6; // ThumbnailWidth + margin (3 on each side)

                if (itemWidth > 0 && viewportWidth > 0)
                {
                    firstVisible = Math.Max(0, (int)(offset / itemWidth));
                    lastVisible = Math.Min(_items.Count - 1, (int)((offset + viewportWidth) / itemWidth));
                }
            }
        }

        // Render the visible items plus a small margin for smooth scrolling.
        int margin = 2;
        for (int i = Math.Max(0, firstVisible - margin); i <= Math.Min(_items.Count - 1, lastVisible + margin); i++)
        {
            requestPage(i);
        }
    }

    private void requestPage(int page)
    {
        if (page < 0 || page >= _items.Count)
        {
            return;
        }

        if (_items[page].Image != null)
        {
            return; // already rendered and cached
        }

        _pending.Enqueue(page);
        startRenderLoop();
    }

    private void startRenderLoop()
    {
        if (_rendering)
        {
            return;
        }

        _rendering = true;
        Task.Run(renderLoop);
    }

    private async Task renderLoop()
    {
        var token = _cts.Token;

        while (!token.IsCancellationRequested && _pending.TryDequeue(out int page))
        {
            if (page < 0 || page >= _items.Count || _items[page].Image != null)
            {
                continue; // stale request or rendered meanwhile
            }

            byte[] imageBytes;
            try
            {
                imageBytes = await Task.Run(() =>
                {
                    lock (_readerLock)
                    {
                        return _reader?.getPageAsImage(page);
                    }
                }, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                continue; // a page that cannot be drawn just stays blank
            }

            if (imageBytes == null)
            {
                continue; // no reader (a new document is loading) -- drop this stale request
            }

            if (token.IsCancellationRequested)
            {
                break;
            }

            var bitmap = ToBitmap(imageBytes);
            Dispatcher.UIThread.Post(() =>
            {
                if (token.IsCancellationRequested || page < 0 || page >= _items.Count)
                {
                    return;
                }

                _items[page].Image = bitmap;
            });
        }

        _rendering = false;
    }

    private static Bitmap? ToBitmap(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0)
        {
            return null;
        }

        using var ms = new System.IO.MemoryStream(imageBytes);
        return new Bitmap(ms);
    }

    private void cancelRendering()
    {
        _cts?.Cancel();
    }

    public void AddToForm(nac.Forms.Form form)
    {
        // The drawer is a fixed-height row that is shown/hidden by toggling
        // IsVisible on the ListBox itself. Using rowAutoHeight:false means the
        // Grid row is sized to the control's Height (200), and IsVisible=false
        // collapses that row to nothing -- a clean show/hide without a blank band.
        _listBox.Height = ThumbnailStripHeight;
        _listBox.IsVisible = _model.ShowThumbnails;

        _model.PropertyChanged += (_s, _args) =>
        {
            if (string.Equals(_args.PropertyName, nameof(_model.ShowThumbnails)))
            {
                Dispatcher.UIThread.Post(() => _listBox.IsVisible = _model.ShowThumbnails);
            }
        };

        form._Extend_AddRowToHost(ctrl: _listBox, functions: null, rowAutoHeight: false);
    }
}
