using Broadside.Viewer.Avalonia;

namespace nacPDFEditor.repos;

public class BroadsidePdfViewer
{
    private readonly global::nacPDFEditor.models.MainWindow _model;

    public PdfView View { get; } = new();

    public BroadsidePdfViewer(global::nacPDFEditor.models.MainWindow model)
    {
        _model = model;

        _model.PropertyChanged += (_s, _args) =>
        {
            if (string.Equals(_args.PropertyName, nameof(_model.PDFFilePath)) &&
                !string.IsNullOrWhiteSpace(_model.PDFFilePath))
            {
                View.Source = _model.PDFFilePath;
            }
        };
    }

    public void AddToForm(nac.Forms.Form form)
    {
        form._Extend_AddRowToHost(ctrl: View, functions: null, rowAutoHeight: true);
    }
}
