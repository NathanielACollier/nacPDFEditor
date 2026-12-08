using Avalonia.Media;
using Broadside.Viewer;
using iText.Kernel.Pdf;
using nac.Forms;
using nac.Forms.model;

namespace nacPDFEditor.repos;

public static class MainWindow
{
    private static nac.Forms.Form __form; // mainly use this to set Title
    private static models.MainWindow model;
    private static byte[] currentPDFData;
    private static BroadsidePdfViewer broadsideViewer;
    private static ThumbnailStrip thumbnailStrip;

    public static async Task run(Form form)
    {
        model = new models.MainWindow();
        model.IsPDFReady = false;
        form.DataContext = model;
        __form = form;

        broadsideViewer = new BroadsidePdfViewer(model);

        model.PropertyChanged += (_s, _args) =>
        {
            if (string.Equals(_args.PropertyName, nameof(model.PDFFilePath)))
            {
                OnPDFFilePathChange();
            }
        };

        form.HorizontalGroup(hg =>
        {
            hg.Text("PDF File: ", style: new Style {width = 50})
                .FilePathFor(nameof(model.PDFFilePath));
        })
        .VerticalGroup(dependOnPDFVG =>
        {
            dependOnPDFVG.HorizontalGroup(navHg =>
                {
                    navHg.Text("Page:", toolbarLabelStyle)
                        .TextBoxFor(nameof(model.currentPageNumber), convertFromUIToModel: (str) =>
                        {
                            if (int.TryParse(str, out int myNum))
                            {
                                return myNum;
                            }

                            return 0;
                        }, style: toolbarTextBoxStyle,
                        onKeyPress: async (_keyArgs) =>
                        {
                            try
                            {
                                if (_keyArgs.Key == Avalonia.Input.Key.Enter)
                                {
                                    await gotoCurrentPage(); // page number changes by them entering in textbox, so just refresh
                                }
                            }
                            catch (Exception ex)
                            {
                                repos.ErrorHandlerWindow.display(__form, ex, "Page Number Textbox Enter Press");
                            }

                        })
                        .TextFor(nameof(model.PageCountDisplayText), style: toolbarLabelStyle)
                        .Button(_f => _f.Image(nameof(model.ImagesLeftArrow)), onClick: onclick_prevPDFPageButton,
                            style: toolbarIconButtonStyle("Previous Page"))
                        .Button(_f => _f.Image(nameof(model.ImagesRightArrow)), onClick: onclick_nextPDFPageButton,
                            style: toolbarIconButtonStyle("Next Page"))
                        .Button(_f => _f.Image(nameof(model.ImagesRotateLeft)), onclick_rotateCurrentPageLeft,
                            style: toolbarIconButtonStyle("Rotate Current Page Left"))
                        .Button(_f => _f.Image(nameof(model.ImagesRotateRight)), onclick_rotateCurrentPageRight,
                            style: toolbarIconButtonStyle("Rotate Current Page Right"))
                        .Button("Thumbnails", onclick_toggleThumbnails,
                            style: toolbarTextButtonStyle("Show / hide page thumbnails"));
                }, style: toolbarRowStyle)
            .HorizontalGroup(zoomHg =>
                {
                    zoomHg.Button("−", onclick_zoomOutButton, style: toolbarTextButtonStyle("Zoom Out"))
                        .TextFor(nameof(model.ZoomDisplayText), style: toolbarLabelStyle)
                        .Button("+", onclick_zoomInButton, style: toolbarTextButtonStyle("Zoom In"))
                        .Button("Fit", onclick_fitPageButton, style: toolbarTextButtonStyle("Fit Page"))
                        .Button("100%", onclick_actualSizeButton, style: toolbarTextButtonStyle("Actual Size (100%)"));
                }, style: toolbarRowStyle);

            broadsideViewer.View.StateChanged += onViewerStateChanged;
            broadsideViewer.AddToForm(dependOnPDFVG);

            thumbnailStrip = new ThumbnailStrip(model);
            thumbnailStrip.NavigateToPage = gotoPageFromThumbnail;
            thumbnailStrip.AddToForm(dependOnPDFVG);
        }, style: new Style{isVisibleModelName = nameof(model.IsPDFReady)})
        .Display();
    }

    private static async Task onclick_rotateCurrentPageRight()
    {
        try
        {
            var pdfData = await Task.Run(() =>
            {
                using (var ms = new System.IO.MemoryStream(currentPDFData))
                {
                    // itext thinks of pages as 1 through end,
                    // and currentPageNumber is the 1-based page the user is on.
                    var alteredPDFData = repos.itextPDFManipulation.rotatePageRight90(pdfStream: ms, model.currentPageNumber);

                    return alteredPDFData;
                }
            });

            await rotateCurrentPageToTempFileAndShow(pdfData);
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Rotate Page Right");
        }
    }

    private static async Task onclick_rotateCurrentPageLeft()
    {
        try
        {
            var pdfData = await Task.Run(() =>
            {
                using (var ms = new System.IO.MemoryStream(currentPDFData))
                {
                    // itext thinks of pages as 1 through end,
                    // and currentPageNumber is the 1-based page the user is on.
                    var alteredPDFData = repos.itextPDFManipulation.rotatePageLeft90(pdfStream: ms, model.currentPageNumber);

                    return alteredPDFData;
                }
            });

            await rotateCurrentPageToTempFileAndShow(pdfData);
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Rotate Page Left");
        }
    }

    private static async Task onclick_nextPDFPageButton()
    {
        try
        {
            broadsideViewer.View.NextPage();
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Next Page Button Click");
        }
    }

    private static async Task onclick_prevPDFPageButton()
    {
        try
        {
            broadsideViewer.View.PreviousPage();
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Previous Page button click");
        }
    }

    private static async Task gotoCurrentPage()
    {
        try
        {
            await gotoPage(model.currentPageNumber - 1);
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Page Number Textbox Enter Press");
        }
    }

    private static async Task gotoPage(int zeroBasedPageIndex)
    {
        if (zeroBasedPageIndex < 0)
        {
            return;
        }

        broadsideViewer.View.GoToPage(zeroBasedPageIndex);
    }

    private static void gotoPageFromThumbnail(int zeroBasedPageIndex)
    {
        broadsideViewer.View.GoToPage(zeroBasedPageIndex);
    }

    private static async Task onclick_toggleThumbnails()
    {
        model.ShowThumbnails = !model.ShowThumbnails;
    }


    private static async Task onclick_zoomInButton()
    {
        try
        {
            broadsideViewer.View.ZoomBy(1.25);
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Zoom In Button Click");
        }
    }

    private static async Task onclick_zoomOutButton()
    {
        try
        {
            broadsideViewer.View.ZoomBy(0.8);
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Zoom Out Button Click");
        }
    }

    private static async Task onclick_fitPageButton()
    {
        try
        {
            broadsideViewer.View.ZoomTo(ZoomMode.FitPage);
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Fit Page Button Click");
        }
    }

    private static async Task onclick_actualSizeButton()
    {
        try
        {
            broadsideViewer.View.ZoomTo(ZoomMode.ActualSize);
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, "Actual Size Button Click");
        }
    }


    private static void onViewerStateChanged(object? sender, Broadside.Viewer.Avalonia.PdfViewStateChangedEventArgs e)
    {
        model.currentPageNumber = e.State.PageIndex + 1;
        model.PageCountDisplayText = $"of {e.State.PageCount - 1}";
        model.ZoomDisplayText = $"{e.State.Zoom * 100:0}%";

        thumbnailStrip?.GoToCurrentPage(e.State.PageIndex);
    }

    private static async Task reloadPDFFileThenRefreshCurrentPageImageDisplay()
    {
        var result = await Task.Run(() =>
        {
            // read in the PDF bytes
            var pdfFileData = System.IO.File.ReadAllBytes(model.PDFFilePath);
            return pdfFileData;
        });

        currentPDFData = result; // save this for rotation
        thumbnailStrip?.Load(currentPDFData); // build the thumbnail strip from the same bytes
    }

    private static async Task rotateCurrentPageToTempFileAndShow(byte[] rotatedData)
    {
        var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "nacPDFEditor_rotated_" + System.IO.Path.GetFileNameWithoutExtension(model.PDFFilePath) + ".pdf");

        await Task.Run(() =>
        {
            System.IO.File.WriteAllBytes(tempPath, rotatedData);
        });

        currentPDFData = rotatedData;
        thumbnailStrip?.Load(rotatedData); // keep thumbnails in sync with the rotation
        broadsideViewer.View.Source = tempPath;
    }

    
    private static async Task OnPDFFilePathChange()
    {
        if (string.IsNullOrWhiteSpace(model.PDFFilePath))
        {
            return;
        }

        try
        {
            model.IsPDFReady = false;

            __form.Title = $"nacPDFEditor (" + System.IO.Path.GetFileName(model.PDFFilePath) + ")";

            await reloadPDFFileThenRefreshCurrentPageImageDisplay();
            
            model.IsPDFReady = true;
        }
        catch (Exception ex)
        {
            await repos.ErrorHandlerWindow.display(__form, ex, $"Load new pdf {model.PDFFilePath}");
        }



    }

    private static readonly Color toolbarTextColor = Color.FromArgb(0xFF, 0x21, 0x25, 0x29);
    private static readonly Color toolbarButtonBackground = Color.FromArgb(0xFF, 0xE8, 0xEC, 0xF0);
    private static readonly Color toolbarRowBackground = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);

    private static Style toolbarRowStyle => new Style
    {
        backgroundColor = toolbarRowBackground,
        height = 34,
    };

    private static Style toolbarLabelStyle => new Style
    {
        foregroundColor = toolbarTextColor,
        backgroundColor = toolbarRowBackground,
        fontSize = 13,
        fontWeight = FontWeight.Normal,
        width = 50,
    };

    private static Style toolbarTextBoxStyle => new Style
    {
        width = 40,
        height = 26,
        fontSize = 13,
    };

    private static Style toolbarIconButtonStyle(string tooltip) => new Style
    {
        foregroundColor = toolbarTextColor,
        backgroundColor = toolbarButtonBackground,
        width = 34,
        height = 26,
        fontSize = 14,
        TooltipText = tooltip,
    };

    private static Style toolbarTextButtonStyle(string tooltip) => new Style
    {
        foregroundColor = toolbarTextColor,
        backgroundColor = toolbarButtonBackground,
        width = 44,
        height = 26,
        fontSize = 13,
        fontWeight = FontWeight.SemiBold,
        TooltipText = tooltip,
    };

}