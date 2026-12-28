Imports System.IO
Imports ISPFEditor.Core.EncodingSupport
Imports ISPFEditor.Core.Engine
Imports ISPFEditor.Core.Highlighting
Imports ISPFEditor.Core.Models
Imports Xunit

Namespace ISPFEditor.Tests
    Public Class EditSessionTests
        Private Function CreateSampleSession(ParamArray lines As String()) As EditSession
            Dim s As New EditSession()
            s.Lines.Clear()
            For Each l In lines
                s.Lines.Add(New EditLine(l))
            Next
            Return s
        End Function

        <Fact>
        Public Sub Find_SupportsTextCharacterHexPictureRegexAndWord()
            Dim s = CreateSampleSession(
                "Alpha beta GAMMA 1234",
                "alphaBeta prefixMatch matchSuffix",
                "Line with AB hex"
            )

            ' Case-insensitive FIND ALL
            Dim r1 = s.ExecutePrimaryCommand("FIND 'alpha' ALL")
            Assert.Equal(0, r1.ReturnCode)
            Assert.Equal(2, s.HighlightedMatches.Count)

            ' Case-sensitive C'...'
            Dim r2 = s.ExecutePrimaryCommand("FIND C'Alpha' ALL")
            Assert.Equal(0, r2.ReturnCode)
            Assert.Single(s.HighlightedMatches)
            Assert.True(s.HighlightedMatches.ContainsKey(0))

            ' WORD boundary
            Dim r3 = s.ExecutePrimaryCommand("FIND 'alpha' ALL WORD")
            Assert.Equal(0, r3.ReturnCode)
            Assert.Single(s.HighlightedMatches)
            Assert.True(s.HighlightedMatches.ContainsKey(0))

            ' Picture string P'####'
            Dim r4 = s.ExecutePrimaryCommand("FIND P'####' ALL")
            Assert.Equal(0, r4.ReturnCode)
            Assert.Single(s.HighlightedMatches)
            Assert.Equal(17, s.HighlightedMatches(0)(0).StartIndex)

            ' Hex string X'4142' = "AB"
            Dim r5 = s.ExecutePrimaryCommand("FIND X'4142' ALL")
            Assert.Equal(0, r5.ReturnCode)
            Assert.Single(s.HighlightedMatches)
            Assert.True(s.HighlightedMatches.ContainsKey(2))

            ' Regex R'match[A-Z]+'
            Dim r6 = s.ExecutePrimaryCommand("FIND R'match[a-z]+' ALL")
            Assert.Equal(0, r6.ReturnCode)
            Assert.Single(s.HighlightedMatches)
            Assert.True(s.HighlightedMatches.ContainsKey(1))
        End Sub

        <Fact>
        Public Sub Change_SupportsPictureUppercaseAndUndo()
            Dim s = CreateSampleSession("hello world", "foo bar")
            Dim res = s.ExecutePrimaryCommand("CHANGE P'<<<<<' P'>>>>>' ALL")
            Assert.Equal(0, res.ReturnCode)
            Assert.Equal("HELLO WORLD", s.Lines(0).Text)
            Assert.Equal("foo bar", s.Lines(1).Text)

            Dim undoRes = s.ExecutePrimaryCommand("UNDO")
            Assert.Equal(0, undoRes.ReturnCode)
            Assert.Equal("hello world", s.Lines(0).Text)
        End Sub

        <Fact>
        Public Sub Exclude_Flip_DeleteExcluded_AndReset()
            Dim s = CreateSampleSession("KEEP 1", "DROP 2", "KEEP 3", "DROP 4")
            s.ExecutePrimaryCommand("X 'DROP' ALL")
            Assert.False(s.Lines(0).IsExcluded)
            Assert.True(s.Lines(1).IsExcluded)
            Assert.False(s.Lines(2).IsExcluded)
            Assert.True(s.Lines(3).IsExcluded)

            s.ExecutePrimaryCommand("FLIP")
            Assert.True(s.Lines(0).IsExcluded)
            Assert.False(s.Lines(1).IsExcluded)

            ' Flip back and delete excluded
            s.ExecutePrimaryCommand("FLIP")
            Dim delRes = s.ExecutePrimaryCommand("DELETE ALL X")
            Assert.Equal(0, delRes.ReturnCode)
            Assert.Equal(2, s.Lines.Count)
            Assert.Equal("KEEP 1", s.Lines(0).Text)
            Assert.Equal("KEEP 3", s.Lines(1).Text)
        End Sub

        <Fact>
        Public Sub LineCommands_BlockCopyMoveDeleteRepeatShiftCase()
            Dim s = CreateSampleSession("line1", "line2", "line3", "line4")

            ' Block Copy CC..CC After line4
            s.Lines(0).PendingLineCommand = "CC"
            s.Lines(1).PendingLineCommand = "CC"
            s.Lines(3).PendingLineCommand = "A"
            Dim res = s.ProcessPendingLineCommands()
            Assert.Equal(0, res.ReturnCode)
            Assert.Equal(6, s.Lines.Count)
            Assert.Equal("line1", s.Lines(4).Text)
            Assert.Equal("line2", s.Lines(5).Text)

            ' Uppercase block UCC..UCC on lines 4..5
            s.Lines(4).PendingLineCommand = "UCC"
            s.Lines(5).PendingLineCommand = "UCC"
            s.ProcessPendingLineCommands()
            Assert.Equal("LINE1", s.Lines(4).Text)
            Assert.Equal("LINE2", s.Lines(5).Text)

            ' Data shift right >>4
            s.Lines(4).PendingLineCommand = ">>4"
            s.Lines(5).PendingLineCommand = ">>"
            s.ProcessPendingLineCommands()
            Assert.Equal("    LINE1", s.Lines(4).Text)
            Assert.Equal("    LINE2", s.Lines(5).Text)

            ' Delete block DD..DD
            s.Lines(4).PendingLineCommand = "DD"
            s.Lines(5).PendingLineCommand = "DD"
            s.ProcessPendingLineCommands()
            Assert.Equal(4, s.Lines.Count)
        End Sub

        <Fact>
        Public Sub LineCommands_LabelsAndRangeChange()
            Dim s = CreateSampleSession("item a", "item b", "item c", "item d")
            s.Lines(1).PendingLineCommand = ".TOP"
            s.Lines(2).PendingLineCommand = ".BOT"
            s.ProcessPendingLineCommands()

            Assert.Equal(".TOP", s.Lines(1).Label)
            Assert.Equal(".BOT", s.Lines(2).Label)

            s.ExecutePrimaryCommand("CHANGE 'item' 'ITEM' .TOP .BOT ALL")
            Assert.Equal("item a", s.Lines(0).Text)
            Assert.Equal("ITEM b", s.Lines(1).Text)
            Assert.Equal("ITEM c", s.Lines(2).Text)
            Assert.Equal("item d", s.Lines(3).Text)
        End Sub

        <Fact>
        Public Sub Sort_CutPaste_AndHexEdit()
            Dim s = CreateSampleSession("003 Charlie", "001 Alpha", "002 Bravo")
            s.ExecutePrimaryCommand("SORT 1 3 A")
            Assert.Equal("001 Alpha", s.Lines(0).Text)
            Assert.Equal("002 Bravo", s.Lines(1).Text)
            Assert.Equal("003 Charlie", s.Lines(2).Text)

            ' Cut and Paste
            s.ExecutePrimaryCommand("CUT CLIP1")
            s.CursorLineIndex = 2
            s.ExecutePrimaryCommand("PASTE CLIP1 AFTER")
            Assert.Equal(6, s.Lines.Count)

            ' Hex nibble edit: '0' (0x30) -> '4' (0x34)
            Assert.True(s.EditHexNibble(0, 1, isUpperNibble:=False, hexChar:="4"c))
            Assert.StartsWith("401", s.Lines(0).Text)
        End Sub

        <Fact>
        Public Sub MacroEngine_ExecutesIsreditScript()
            Dim s = CreateSampleSession("hello", "world", "hello again")
            Dim script = {
                "/* REXX */",
                "ADDRESS ISREDIT",
                "ISREDIT MACRO",
                "ISREDIT CHANGE 'hello' 'HELLO' ALL",
                "ISREDIT SORT 1 10 A",
                "EXIT 0"
            }
            Dim res = s.MacroRunner.ExecuteScriptLines(s, script)
            Assert.Equal(0, res.ReturnCode)
            Assert.Equal("HELLO", s.Lines(0).Text)
            Assert.Equal("HELLO again", s.Lines(1).Text)
            Assert.Equal("world", s.Lines(2).Text)
        End Sub

        <Fact>
        Public Sub FileLoadAndSave_PreservesLineEndings()
            Dim tmpFile = Path.Combine(Path.GetTempPath(), $"ispf_test_{Guid.NewGuid():N}.txt")
            Try
                File.WriteAllText(tmpFile, "Line A" & vbLf & "Line B" & vbLf)
                Dim s = EditSession.OpenFile(tmpFile, EditMode.Edit)
                Assert.False(s.Profile.UseCrLf)
                Assert.Equal(2, s.Lines.Count)

                s.ExecutePrimaryCommand("CHANGE 'Line' 'Row' ALL")
                Dim saveRes = s.ExecutePrimaryCommand("SAVE")
                Assert.Equal(0, saveRes.ReturnCode)
                Assert.False(s.IsModified)

                Dim saved = File.ReadAllText(tmpFile)
                Assert.Equal("Row A" & vbLf & "Row B" & vbLf, saved)
            Finally
                If File.Exists(tmpFile) Then File.Delete(tmpFile)
            End Try
        End Sub

        <Fact>
        Public Sub SyntaxHighlighter_DetectsAndTokenizesBashBatchPowerShellAndCommonLangs()
            ' Bash (shebang + variables + keywords + flags + comments)
            Assert.Equal("BASH", SyntaxHighlighter.DetectLanguage("deploy.sh"))
            Assert.Equal("BASH", SyntaxHighlighter.DetectLanguage("script_no_ext", "#!/usr/bin/env bash"))
            Dim bashSpans = SyntaxHighlighter.TokenizeLine("if [ -f ""$HOME/test"" ]; then echo ${USER} # ok", "BASH")
            Assert.Contains(bashSpans, Function(sp) sp.Kind = SyntaxTokenKind.Keyword)
            Assert.Contains(bashSpans, Function(sp) sp.Kind = SyntaxTokenKind.Preprocessor) ' -f
            Assert.Contains(bashSpans, Function(sp) sp.Kind = SyntaxTokenKind.StringLiteral)
            Assert.Contains(bashSpans, Function(sp) sp.Kind = SyntaxTokenKind.Variable)     ' ${USER}
            Assert.Contains(bashSpans, Function(sp) sp.Kind = SyntaxTokenKind.Comment)

            ' Windows Batch (.bat / .cmd)
            Assert.Equal("BATCH", SyntaxHighlighter.DetectLanguage("build.bat"))
            Assert.Equal("BATCH", SyntaxHighlighter.DetectLanguage("run.cmd"))
            Dim batRem = SyntaxHighlighter.TokenizeLine("REM build script", "BATCH")
            Assert.Single(batRem)
            Assert.Equal(SyntaxTokenKind.Comment, batRem(0).Kind)
            Dim batLbl = SyntaxHighlighter.TokenizeLine(":START", "BATCH")
            Assert.Equal(SyntaxTokenKind.Preprocessor, batLbl(0).Kind)
            Dim batCmd = SyntaxHighlighter.TokenizeLine("IF EXIST ""%TEMP%\a.txt"" CALL :DONE", "BATCH")
            Assert.Contains(batCmd, Function(sp) sp.Kind = SyntaxTokenKind.Keyword)
            Assert.Contains(batCmd, Function(sp) sp.Kind = SyntaxTokenKind.StringLiteral)

            ' PowerShell (.ps1)
            Assert.Equal("POWERSHELL", SyntaxHighlighter.DetectLanguage("setup.ps1"))
            Dim psSpans = SyntaxHighlighter.TokenizeLine("Get-ChildItem -Path $env:TEMP | ForEach-Object { $_ } # list", "POWERSHELL")
            Assert.Contains(psSpans, Function(sp) sp.Kind = SyntaxTokenKind.TypeName)      ' Get-ChildItem
            Assert.Contains(psSpans, Function(sp) sp.Kind = SyntaxTokenKind.Preprocessor)  ' -Path
            Assert.Contains(psSpans, Function(sp) sp.Kind = SyntaxTokenKind.Variable)      ' $env:TEMP
            Assert.Contains(psSpans, Function(sp) sp.Kind = SyntaxTokenKind.Comment)

            ' Mainframe & common languages
            Assert.Equal("COBOL", SyntaxHighlighter.DetectLanguage("HELLO.CBL"))
            Assert.Equal("JCL", SyntaxHighlighter.DetectLanguage("RUN.JCL"))
            Assert.Equal("REXX", SyntaxHighlighter.DetectLanguage("MYMACRO.REX"))
            Assert.Equal("VB", SyntaxHighlighter.DetectLanguage("Program.vb"))
            Assert.Equal("CSHARP", SyntaxHighlighter.DetectLanguage("App.cs"))
            Assert.Equal("PYTHON", SyntaxHighlighter.DetectLanguage("tool.py"))
            Assert.Equal("SQL", SyntaxHighlighter.DetectLanguage("query.sql"))
            Assert.Equal("XML", SyntaxHighlighter.DetectLanguage("project.vbproj"))

            ' HILITE primary command alias normalization
            Dim s = CreateSampleSession("Get-Process -Name pwsh")
            Dim hiRes = s.ExecutePrimaryCommand("HILITE PS1")
            Assert.Equal(0, hiRes.ReturnCode)
            Assert.Equal("POWERSHELL", s.Profile.HiliteMode)
        End Sub

        <Fact>
        Public Sub InsertLine_ContinuesInsertingOnEnterUntilBlankLineEntered()
            Dim s = CreateSampleSession("First line", "Last line")

            ' 1. Type I on line 1 and press Enter -> inserts '''''' at index 1
            s.Lines(0).PendingLineCommand = "I"
            s.ProcessPendingLineCommands()
            Assert.Equal(3, s.Lines.Count)
            Assert.True(s.Lines(1).IsInsertedBlank)
            Assert.Equal(1, s.CursorLineIndex)

            ' 2. Type text into inserted line 1 and press Enter -> finalizes line 1 and auto-inserts new '''''' at index 2
            s.EditCharAt(1, 1, "A"c, insertMode:=False)
            s.EditCharAt(1, 2, "B"c, insertMode:=False)
            Assert.True(s.Lines(1).IsInsertedBlank)
            s.ProcessPendingLineCommands()
            Assert.Equal(4, s.Lines.Count)
            Assert.Equal("AB", s.Lines(1).Text)
            Assert.False(s.Lines(1).IsInsertedBlank)
            Assert.True(s.Lines(2).IsInsertedBlank)
            Assert.Equal(2, s.CursorLineIndex)

            ' 3. Type text into inserted line 2 and press Enter -> auto-inserts new '''''' at index 3
            s.EditCharAt(2, 1, "C"c, insertMode:=False)
            s.ProcessPendingLineCommands()
            Assert.Equal(5, s.Lines.Count)
            Assert.Equal("C", s.Lines(2).Text)
            Assert.True(s.Lines(3).IsInsertedBlank)
            Assert.Equal(3, s.CursorLineIndex)

            ' 4. Press Enter on empty '''''' line 3 -> collapses empty line and exits insert mode
            s.ProcessPendingLineCommands()
            Assert.Equal(4, s.Lines.Count)
            Assert.Equal("First line", s.Lines(0).Text)
            Assert.Equal("AB", s.Lines(1).Text)
            Assert.Equal("C", s.Lines(2).Text)
            Assert.Equal("Last line", s.Lines(3).Text)
            Assert.All(s.Lines, Sub(ln) Assert.False(ln.IsInsertedBlank))
        End Sub

        <Fact>
        Public Sub Ebcdic_AutoDetectsDecodesAsAsciiEditsHexAndSavesBackAsEbcdic()
            Dim tmpFile = Path.Combine(Path.GetTempPath(), $"ispf_ebcdic_{Guid.NewGuid():N}.jcl")
            Try
                ' Write an authentic EBCDIC CP1047 0x15-NEL delimited JCL file
                Dim originalLines = {"//TESTJOB  JOB (ACCT),'HELLO'", "//STEP1    EXEC PGM=IEFBR14"}
                Dim rawEbcdic = EbcdicCodec.EncodeFile(originalLines, FileEncodingKind.EbcdicCp1047, EbcdicLineDelimiter.Nel, 0)
                File.WriteAllBytes(tmpFile, rawEbcdic)

                ' Open without explicit flags -> auto-detects EBCDIC CP1047 and displays as ASCII
                Dim s = EditSession.OpenFile(tmpFile, EditMode.Edit)
                Assert.Equal(FileEncodingKind.EbcdicCp1047, s.FileEncoding)
                Assert.Equal(EbcdicLineDelimiter.Nel, s.EbcdicDelimiter)
                Assert.Equal(2, s.Lines.Count)
                Assert.Equal("//TESTJOB  JOB (ACCT),'HELLO'", s.Lines(0).Text)
                Assert.Equal("//STEP1    EXEC PGM=IEFBR14", s.Lines(1).Text)

                ' Modify text and save -> must write BACK as EBCDIC CP1047 with 0x15 NEL!
                s.ExecutePrimaryCommand("CHANGE 'HELLO' 'WORLD' ALL")
                Assert.Equal("//TESTJOB  JOB (ACCT),'WORLD'", s.Lines(0).Text)
                Dim saveRes = s.ExecutePrimaryCommand("SAVE")
                Assert.Equal(0, saveRes.ReturnCode)

                Dim savedBytes = File.ReadAllBytes(tmpFile)
                Assert.True(EbcdicCodec.LooksLikeEbcdic(savedBytes))
                ' Verify 'W' in EBCDIC is 0xE6 and space is 0x40, and delimiter is 0x15
                Assert.Contains(CByte(&HE6), savedBytes)
                Assert.Contains(CByte(&H40), savedBytes)
                Assert.Contains(CByte(&H15), savedBytes)

                ' Re-open and verify exact round-trip
                Dim s2 = EditSession.OpenFile(tmpFile, EditMode.Edit)
                Assert.Equal("//TESTJOB  JOB (ACCT),'WORLD'", s2.Lines(0).Text)

                ' Verify EBCDIC hex edit: 'A' (0xC1) -> 'B' (0xC2)
                s2.Lines(0).Text = "A"
                Assert.True(s2.EditHexNibble(0, 1, isUpperNibble:=False, hexChar:="2"c))
                Assert.Equal("B", s2.Lines(0).Text)
            Finally
                If File.Exists(tmpFile) Then File.Delete(tmpFile)
            End Try
        End Sub

        <Fact>
        Public Sub Ebcdic_FixedLrecl80_RoundTripsWithEbcdicSpacePadding()
            Dim tmpFile = Path.Combine(Path.GetTempPath(), $"ispf_lrecl80_{Guid.NewGuid():N}.cob")
            Try
                Dim cards = {"       IDENTIFICATION DIVISION.", "       PROGRAM-ID. HELLO."}
                Dim raw = EbcdicCodec.EncodeFile(cards, FileEncodingKind.EbcdicCp037, EbcdicLineDelimiter.FixedRecord, 80)
                Assert.Equal(160, raw.Length)
                File.WriteAllBytes(tmpFile, raw)

                ' Auto-detects EBCDIC + 80-byte fixed records
                Dim s = EditSession.OpenFile(tmpFile, EditMode.Edit)
                Assert.Equal(EbcdicLineDelimiter.FixedRecord, s.EbcdicDelimiter)
                Assert.Equal(80, s.FixedLrecl)
                Assert.Equal(2, s.Lines.Count)
                Assert.StartsWith("       IDENTIFICATION DIVISION.", s.Lines(0).Text)

                ' Edit and save back -> stays exact 160 bytes padded with EBCDIC 0x40
                s.ExecutePrimaryCommand("CHANGE 'HELLO' 'WORLD' ALL")
                s.ExecutePrimaryCommand("SAVE")
                Dim saved = File.ReadAllBytes(tmpFile)
                Assert.Equal(160, saved.Length)
                Assert.Equal(CByte(&H40), saved(79))
                Assert.Equal(CByte(&H40), saved(159))
            Finally
                If File.Exists(tmpFile) Then File.Delete(tmpFile)
            End Try
        End Sub
    End Class
End Namespace
