Imports System.IO
Imports ISPFEditor.Core.Engine
Imports ISPFEditor.Core.Models

Namespace Macros
    ''' <summary>
    ''' Executes ISREDIT-style macro scripts against an EditSession.
    ''' Supports native ISREDIT script files (.ispm / .macro / .rex with ISREDIT lines),
    ''' tracking standard ISPF return codes (0, 4, 8, 12, 20).
    ''' </summary>
    Public Class MacroEngine
        Public Function ExecuteScriptFile(session As EditSession, scriptPath As String, Optional macroArgs As String = "") As CommandResult
            If String.IsNullOrWhiteSpace(scriptPath) OrElse Not File.Exists(scriptPath) Then
                Return CommandResult.Err("Macro not found", $"Macro file not found: {scriptPath}", 12)
            End If

            Dim lines = File.ReadAllLines(scriptPath)
            Return ExecuteScriptLines(session, lines, macroArgs)
        End Function

        Public Function ExecuteScriptLines(session As EditSession, scriptLines As IEnumerable(Of String), Optional macroArgs As String = "") As CommandResult
            Dim lastRc As Integer = 0
            Dim lastResult As CommandResult = CommandResult.Ok("Macro completed")
            Dim executedCount As Integer = 0

            For Each rawLine In scriptLines
                Dim trimmed = rawLine.Trim()
                If String.IsNullOrEmpty(trimmed) OrElse
                   trimmed.StartsWith("/*") OrElse
                   trimmed.StartsWith("--") OrElse
                   trimmed.StartsWith("#") Then
                    Continue For
                End If

                ' Strip optional "ISREDIT " or "ADDRESS ISREDIT " prefix
                Dim cmd = trimmed
                If cmd.StartsWith("ADDRESS ISREDIT", StringComparison.OrdinalIgnoreCase) Then
                    Continue For
                End If
                If cmd.StartsWith("ISREDIT ", StringComparison.OrdinalIgnoreCase) Then
                    cmd = cmd.Substring(8).Trim()
                End If

                ' Strip surrounding quotes if written in REXX style: "FIND 'FOO'"
                If cmd.Length >= 2 AndAlso cmd.StartsWith("""") AndAlso cmd.EndsWith("""") Then
                    cmd = cmd.Substring(1, cmd.Length - 2)
                End If

                If cmd.StartsWith("MACRO", StringComparison.OrdinalIgnoreCase) Then
                    Continue For
                End If

                If cmd.StartsWith("EXIT", StringComparison.OrdinalIgnoreCase) Then
                    Dim parts = cmd.Split(" "c, StringSplitOptions.RemoveEmptyEntries)
                    Dim exitRc As Integer = lastRc
                    If parts.Length >= 2 Then
                        Integer.TryParse(parts(1), exitRc)
                    End If
                    lastResult.ReturnCode = exitRc
                    Return lastResult
                End If

                ' Substitute $ARGS placeholder if present
                If cmd.Contains("$ARGS") Then
                    cmd = cmd.Replace("$ARGS", macroArgs)
                End If

                lastResult = session.ExecutePrimaryCommand(cmd)
                lastRc = lastResult.ReturnCode
                executedCount += 1

                If lastRc >= 20 Then
                    Return CommandResult.Err($"Macro error RC={lastRc}", $"Macro aborted at '{cmd}': {lastResult.LongMessage}", lastRc)
                End If
            Next

            If String.IsNullOrEmpty(lastResult.ShortMessage) Then
                lastResult.ShortMessage = $"Macro done ({executedCount} cmds)"
            End If
            Return lastResult
        End Function
    End Class
End Namespace
