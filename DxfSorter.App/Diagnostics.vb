Imports System.Windows.Forms
Imports System.IO
Imports System.Text

Friend Module Diagnostics
    Private ReadOnly gate As New Object
    Public ReadOnly Property LogPath As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "error.log")
        End Get
    End Property
    Public Function Record(context As String, failure As Exception) As String
        Try
            SyncLock gate
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath))
                Dim entry = $"{DateTimeOffset.Now:O} | {context} | version {GetType(MainForm).Assembly.GetName().Version}" & Environment.NewLine & failure.ToString() & Environment.NewLine & Environment.NewLine
                File.AppendAllText(LogPath, entry, New UTF8Encoding(False))
            End SyncLock
            Return LogPath
        Catch
            ' A log folder access failure must never hide the original exception.
            Return "(vealogi salvestamine ebaõnnestus)"
        End Try
    End Function
    Public Sub ShowError(owner As IWin32Window, context As String, failure As Exception)
        Dim log = Record(context, failure)
        MessageBox.Show(owner, context & ": " & failure.Message & Environment.NewLine & Environment.NewLine & "Vealogi: " & log,
                        "DXF sorteerija — viga", MessageBoxButtons.OK, MessageBoxIcon.Error)
    End Sub
End Module
