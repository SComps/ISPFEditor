Imports System.IO
Imports ISPFEditor.Core.EncodingSupport
Imports ISPFEditor.Core.Models
Imports ISPFEditor.UI
Imports Terminal.Gui.App

Module Program
    Sub Main(args As String())
        Dim targetMode As EditMode = EditMode.Edit
        Dim targetPath As String = String.Empty
        Dim forcedEncoding As FileEncodingKind? = Nothing
        Dim fixedLrecl As Integer = 0

        Dim i As Integer = 0
        While i < args.Length
            Dim arg = args(i)
            Select Case arg.ToLowerInvariant()
                Case "--view", "-v"
                    targetMode = EditMode.View
                Case "--browse", "-b"
                    targetMode = EditMode.Browse
                Case "--ebcdic", "--cp1047"
                    forcedEncoding = FileEncodingKind.EbcdicCp1047
                Case "--cp037"
                    forcedEncoding = FileEncodingKind.EbcdicCp037
                Case "--ascii", "--utf8"
                    forcedEncoding = FileEncodingKind.Utf8
                Case "--lrecl"
                    If i + 1 < args.Length AndAlso Integer.TryParse(args(i + 1), fixedLrecl) Then
                        i += 1
                    End If
                Case "--help", "-h"
                    Console.WriteLine("ISPFEditor - Cross-Platform z/OS ISPF Editor TUI (.NET 10 / VB.NET)")
                    Console.WriteLine("Usage: ISPFEditor [--view | --browse] [--ebcdic | --cp037 | --cp1047 | --ascii] [--lrecl N] [file_or_directory]")
                    Return
                Case Else
                    targetPath = arg
            End Select
            i += 1
        End While

        Try
            Using app As IApplication = Application.Create()
                app.Init()
                Using shell As New IspfShell(app)
                    If String.IsNullOrWhiteSpace(targetPath) Then
                        shell.OpenDirectoryBrowser(Environment.CurrentDirectory)
                    ElseIf Directory.Exists(targetPath) Then
                        shell.OpenDirectoryBrowser(targetPath)
                    Else
                        shell.OpenFileSession(targetPath, targetMode, forcedEncoding, fixedLrecl)
                    End If
                    app.Run(shell)
                End Using
            End Using
        Catch ex As Exception
            Try
                Console.ResetColor()
            Catch
            End Try
            Console.Error.WriteLine($"ISPFEditor error: {ex.Message}")
            Environment.ExitCode = 1
        End Try
    End Sub
End Module
