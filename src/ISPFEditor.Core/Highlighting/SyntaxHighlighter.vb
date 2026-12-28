Imports System.IO

Namespace Highlighting
    Public Enum SyntaxTokenKind
        Normal
        Keyword
        TypeName
        Comment
        StringLiteral
        Number
        Variable
        Preprocessor
        [Operator]
    End Enum

    Public Structure SyntaxSpan
        Public Property StartIndex As Integer
        Public Property Length As Integer
        Public Property Kind As SyntaxTokenKind

        Public Sub New(startIndex As Integer, length As Integer, kind As SyntaxTokenKind)
            Me.StartIndex = startIndex
            Me.Length = length
            Me.Kind = kind
        End Sub
    End Structure

    Public Class LanguageSpec
        Public Property Name As String
        Public Property CaseSensitive As Boolean = True
        Public Property LineComments As String() = Array.Empty(Of String)()
        Public Property BlockCommentStart As String = String.Empty
        Public Property BlockCommentEnd As String = String.Empty
        Public Property Keywords As HashSet(Of String)
        Public Property TypesOrBuiltins As HashSet(Of String)
        Public Property SupportsDollarVars As Boolean = False
        Public Property SupportsPercentVars As Boolean = False
        Public Property SupportsDashFlags As Boolean = False
        Public Property SupportsBacktickStrings As Boolean = False
        Public Property SpecialMode As String = String.Empty
    End Class

    Public Module SyntaxHighlighter
        Private ReadOnly _languages As New Dictionary(Of String, LanguageSpec)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _extMap As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

        Sub New()
            RegisterAllLanguages()
        End Sub

        Public Function GetSupportedLanguages() As IReadOnlyList(Of String)
            Return _languages.Keys.OrderBy(Function(k) k).ToList()
        End Function

        Public Function ResolveLanguage(hiliteMode As String, filePath As String, Optional firstLine As String = "") As String
            If String.Equals(hiliteMode, "OFF", StringComparison.OrdinalIgnoreCase) Then
                Return "OFF"
            End If
            If Not String.IsNullOrWhiteSpace(hiliteMode) AndAlso Not String.Equals(hiliteMode, "AUTO", StringComparison.OrdinalIgnoreCase) Then
                Dim mapped = NormalizeAlias(hiliteMode)
                If _languages.ContainsKey(mapped) Then Return mapped
            End If
            Return DetectLanguage(filePath, firstLine)
        End Function

        Public Function DetectLanguage(filePath As String, Optional firstLine As String = "") As String
            If Not String.IsNullOrWhiteSpace(filePath) Then
                Dim ext = Path.GetExtension(filePath).ToLowerInvariant()
                If _extMap.ContainsKey(ext) Then
                    Return _extMap(ext)
                End If
                Dim fileName = Path.GetFileName(filePath).ToLowerInvariant()
                If fileName = "makefile" OrElse fileName = "dockerfile" Then Return "BASH"
                If fileName = ".bashrc" OrElse fileName = ".bash_profile" OrElse fileName = ".zshrc" OrElse fileName = ".profile" Then Return "BASH"
            End If

            ' Fallback: inspect first line (shebang, REXX header, JCL card, XML)
            If Not String.IsNullOrWhiteSpace(firstLine) Then
                Dim fl = firstLine.Trim()
                If fl.StartsWith("#!") Then
                    If fl.Contains("python") Then Return "PYTHON"
                    If fl.Contains("pwsh") OrElse fl.Contains("powershell") Then Return "POWERSHELL"
                    If fl.Contains("node") Then Return "JS"
                    Return "BASH"
                End If
                If fl.StartsWith("/*") AndAlso fl.IndexOf("REXX", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "REXX"
                If fl.StartsWith("//") AndAlso (fl.Contains(" JOB ") OrElse fl.Contains(" EXEC ") OrElse fl.Contains(" DD ")) Then Return "JCL"
                If fl.StartsWith("<?xml") OrElse fl.StartsWith("<!DOCTYPE") Then Return "XML"
                If fl.StartsWith("@echo", StringComparison.OrdinalIgnoreCase) Then Return "BATCH"
            End If

            Return "OFF"
        End Function

        Public Function NormalizeAlias(name As String) As String
            Select Case name.Trim().ToUpperInvariant()
                Case "SH", "SHELL", "ZSH", "KSH" : Return "BASH"
                Case "BAT", "CMD", "DOS" : Return "BATCH"
                Case "PS", "PS1", "PWSH", "POWERSHELL" : Return "POWERSHELL"
                Case "VB", "VBNET", "VB.NET" : Return "VB"
                Case "CS", "C#", "CSHARP" : Return "CSHARP"
                Case "C", "CPP", "C++", "CXX", "H", "HPP" : Return "C"
                Case "PY", "PYTHON" : Return "PYTHON"
                Case "JS", "TS", "JAVASCRIPT", "TYPESCRIPT" : Return "JS"
                Case "JAVA" : Return "JAVA"
                Case "COB", "COBOL" : Return "COBOL"
                Case "JCL" : Return "JCL"
                Case "REX", "REXX" : Return "REXX"
                Case "ASM", "HLASM", "BAL" : Return "ASM"
                Case "SQL" : Return "SQL"
                Case "XML", "HTML", "HTM", "XAML", "VBPROJ", "CSPROJ", "SLNX" : Return "XML"
                Case "JSON" : Return "JSON"
                Case "YAML", "YML" : Return "YAML"
                Case Else : Return name.Trim().ToUpperInvariant()
            End Select
        End Function

        Public Function TokenizeLine(lineText As String, languageName As String) As List(Of SyntaxSpan)
            Dim spans As New List(Of SyntaxSpan)()
            If String.IsNullOrEmpty(lineText) OrElse String.IsNullOrEmpty(languageName) OrElse languageName = "OFF" Then
                Return spans
            End If

            Dim spec As LanguageSpec = Nothing
            If Not _languages.TryGetValue(languageName, spec) Then
                Return spans
            End If

            ' Special full-line rules for JCL, COBOL, BATCH, XML
            Select Case spec.SpecialMode
                Case "JCL"
                    Return TokenizeJclLine(lineText, spec)
                Case "COBOL"
                    If lineText.Length >= 7 AndAlso (lineText(6) = "*"c OrElse lineText(6) = "/"c) Then
                        spans.Add(New SyntaxSpan(0, lineText.Length, SyntaxTokenKind.Comment))
                        Return spans
                    End If
                Case "BATCH"
                    Return TokenizeBatchLine(lineText, spec)
                Case "XML"
                    Return TokenizeXmlLine(lineText)
            End Select

            Dim i As Integer = 0
            Dim n As Integer = lineText.Length

            ' Shebang line
            If i = 0 AndAlso lineText.StartsWith("#!") Then
                spans.Add(New SyntaxSpan(0, n, SyntaxTokenKind.Preprocessor))
                Return spans
            End If

            ' C/C++ preprocessor directive (#include, #define, etc.)
            If spec.Name = "C" Then
                Dim trimmed = lineText.TrimStart()
                If trimmed.StartsWith("#") Then
                    spans.Add(New SyntaxSpan(0, n, SyntaxTokenKind.Preprocessor))
                    Return spans
                End If
            End If

            While i < n
                Dim ch = lineText(i)

                ' 1. Line comments
                Dim matchedLineComment = False
                For Each lc In spec.LineComments
                    If StartsWithAt(lineText, i, lc, spec.CaseSensitive) Then
                        spans.Add(New SyntaxSpan(i, n - i, SyntaxTokenKind.Comment))
                        Return spans
                    End If
                Next
                If matchedLineComment Then Exit While

                ' 2. Inline block comments (/* ... */ or <# ... #>)
                If Not String.IsNullOrEmpty(spec.BlockCommentStart) AndAlso StartsWithAt(lineText, i, spec.BlockCommentStart, True) Then
                    Dim closeIdx = lineText.IndexOf(spec.BlockCommentEnd, i + spec.BlockCommentStart.Length, StringComparison.Ordinal)
                    Dim endPos = If(closeIdx >= 0, closeIdx + spec.BlockCommentEnd.Length, n)
                    spans.Add(New SyntaxSpan(i, endPos - i, SyntaxTokenKind.Comment))
                    i = endPos
                    Continue While
                End If

                ' 3. Strings ("...", '...', `...`)
                If ch = """"c OrElse (ch = "'"c AndAlso spec.Name <> "VB") OrElse (ch = "`"c AndAlso spec.SupportsBacktickStrings) Then
                    Dim quote = ch
                    Dim start = i
                    i += 1
                    While i < n
                        If lineText(i) = "\"c AndAlso spec.Name <> "SQL" AndAlso spec.Name <> "COBOL" AndAlso spec.Name <> "REXX" Then
                            i += 2
                        ElseIf lineText(i) = quote Then
                            i += 1
                            Exit While
                        Else
                            i += 1
                        End If
                    End While
                    spans.Add(New SyntaxSpan(start, Math.Min(n, i) - start, SyntaxTokenKind.StringLiteral))
                    Continue While
                End If

                ' 4. Variables ($VAR, ${VAR}, $env:PATH, $(...)) for Bash & PowerShell
                If spec.SupportsDollarVars AndAlso ch = "$"c AndAlso i + 1 < n Then
                    Dim start = i
                    i += 1
                    If lineText(i) = "{"c Then
                        i += 1
                        While i < n AndAlso lineText(i) <> "}"c
                            i += 1
                        End While
                        If i < n Then i += 1
                    Else
                        While i < n AndAlso (Char.IsLetterOrDigit(lineText(i)) OrElse lineText(i) = "_"c OrElse lineText(i) = ":"c OrElse lineText(i) = "?"c OrElse lineText(i) = "@"c OrElse lineText(i) = "#"c)
                            i += 1
                        End While
                    End If
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Variable))
                    Continue While
                End If

                ' 5. PowerShell / Bash dash parameters (-Path, --flag)
                If spec.SupportsDashFlags AndAlso ch = "-"c AndAlso (i = 0 OrElse Char.IsWhiteSpace(lineText(i - 1))) AndAlso i + 1 < n AndAlso (Char.IsLetter(lineText(i + 1)) OrElse lineText(i + 1) = "-"c) Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso (Char.IsLetterOrDigit(lineText(i)) OrElse lineText(i) = "-"c OrElse lineText(i) = "_"c)
                        i += 1
                    End While
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Preprocessor))
                    Continue While
                End If

                ' 6. Numbers
                If Char.IsDigit(ch) AndAlso (i = 0 OrElse Not IsIdentChar(lineText(i - 1), spec)) Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso (Char.IsLetterOrDigit(lineText(i)) OrElse lineText(i) = "."c OrElse lineText(i) = "_"c)
                        i += 1
                    End While
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Number))
                    Continue While
                End If

                ' 7. Identifiers & Keywords
                If IsIdentStart(ch, spec) Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso IsIdentChar(lineText(i), spec)
                        i += 1
                    End While
                    Dim word = lineText.Substring(start, i - start)
                    If spec.Keywords.Contains(word) Then
                        spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Keyword))
                    ElseIf spec.TypesOrBuiltins.Contains(word) Then
                        spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.TypeName))
                    ElseIf spec.Name = "POWERSHELL" AndAlso word.Contains("-"c) AndAlso IsPowerShellCmdlet(word) Then
                        spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.TypeName))
                    End If
                    Continue While
                End If

                i += 1
            End While

            Return spans
        End Function

        Private Function TokenizeBatchLine(lineText As String, spec As LanguageSpec) As List(Of SyntaxSpan)
            Dim spans As New List(Of SyntaxSpan)()
            Dim n = lineText.Length
            Dim trimmed = lineText.TrimStart()
            Dim leadSpaces = n - trimmed.Length

            ' Batch comments: :: or REM
            If trimmed.StartsWith("::") OrElse
               trimmed.Equals("REM", StringComparison.OrdinalIgnoreCase) OrElse
               trimmed.StartsWith("REM ", StringComparison.OrdinalIgnoreCase) OrElse
               trimmed.StartsWith("@REM ", StringComparison.OrdinalIgnoreCase) Then
                spans.Add(New SyntaxSpan(leadSpaces, n - leadSpaces, SyntaxTokenKind.Comment))
                Return spans
            End If

            ' Batch label: :MyLabel
            If trimmed.StartsWith(":") AndAlso Not trimmed.StartsWith("::") Then
                spans.Add(New SyntaxSpan(leadSpaces, n - leadSpaces, SyntaxTokenKind.Preprocessor))
                Return spans
            End If

            Dim i = 0
            While i < n
                Dim ch = lineText(i)
                If ch = """"c Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso lineText(i) <> """"c
                        i += 1
                    End While
                    If i < n Then i += 1
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.StringLiteral))
                    Continue While
                End If

                ' %VAR%, %%i, %1, !VAR!
                If ch = "%"c OrElse ch = "!"c Then
                    Dim delim = ch
                    Dim start = i
                    i += 1
                    If delim = "%"c AndAlso i < n AndAlso (Char.IsDigit(lineText(i)) OrElse lineText(i) = "*"c OrElse lineText(i) = "~"c) Then
                        While i < n AndAlso Not Char.IsWhiteSpace(lineText(i)) AndAlso lineText(i) <> """"c
                            i += 1
                        End While
                    ElseIf delim = "%"c AndAlso i < n AndAlso lineText(i) = "%"c Then
                        i += 1
                        If i < n AndAlso Char.IsLetterOrDigit(lineText(i)) Then i += 1
                    Else
                        While i < n AndAlso lineText(i) <> delim AndAlso Not Char.IsWhiteSpace(lineText(i))
                            i += 1
                        End While
                        If i < n AndAlso lineText(i) = delim Then i += 1
                    End If
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Variable))
                    Continue While
                End If

                If ch = "@"c AndAlso i = leadSpaces Then
                    spans.Add(New SyntaxSpan(i, 1, SyntaxTokenKind.Operator))
                    i += 1
                    Continue While
                End If

                If Char.IsLetter(ch) Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso (Char.IsLetterOrDigit(lineText(i)) OrElse lineText(i) = "_"c)
                        i += 1
                    End While
                    Dim word = lineText.Substring(start, i - start)
                    If spec.Keywords.Contains(word) Then
                        spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Keyword))
                    ElseIf spec.TypesOrBuiltins.Contains(word) Then
                        spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.TypeName))
                    End If
                    Continue While
                End If

                i += 1
            End While
            Return spans
        End Function

        Private Function TokenizeJclLine(lineText As String, spec As LanguageSpec) As List(Of SyntaxSpan)
            Dim spans As New List(Of SyntaxSpan)()
            Dim n = lineText.Length
            If lineText.StartsWith("//*") Then
                spans.Add(New SyntaxSpan(0, n, SyntaxTokenKind.Comment))
                Return spans
            End If
            If lineText.StartsWith("//") OrElse lineText.StartsWith("/*") Then
                spans.Add(New SyntaxSpan(0, 2, SyntaxTokenKind.Preprocessor))
            End If

            Dim i = 2
            While i < n
                Dim ch = lineText(i)
                If ch = "'"c Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso lineText(i) <> "'"c : i += 1 : End While
                    If i < n Then i += 1
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.StringLiteral))
                    Continue While
                End If
                If ch = "&"c Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso (Char.IsLetterOrDigit(lineText(i)) OrElse lineText(i) = "@"c OrElse lineText(i) = "#"c OrElse lineText(i) = "$"c)
                        i += 1
                    End While
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Variable))
                    Continue While
                End If
                If Char.IsLetter(ch) Then
                    Dim start = i
                    i += 1
                    While i < n AndAlso (Char.IsLetterOrDigit(lineText(i)) OrElse lineText(i) = "-"c) : i += 1 : End While
                    Dim word = lineText.Substring(start, i - start)
                    If spec.Keywords.Contains(word) Then
                        spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Keyword))
                    ElseIf spec.TypesOrBuiltins.Contains(word) Then
                        spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.TypeName))
                    End If
                    Continue While
                End If
                i += 1
            End While
            Return spans
        End Function

        Private Function TokenizeXmlLine(lineText As String) As List(Of SyntaxSpan)
            Dim spans As New List(Of SyntaxSpan)()
            Dim i = 0
            Dim n = lineText.Length
            While i < n
                If StartsWithAt(lineText, i, "<!--", True) Then
                    Dim close = lineText.IndexOf("-->", i + 4, StringComparison.Ordinal)
                    Dim endPos = If(close >= 0, close + 3, n)
                    spans.Add(New SyntaxSpan(i, endPos - i, SyntaxTokenKind.Comment))
                    i = endPos
                    Continue While
                End If
                If lineText(i) = "<"c Then
                    Dim start = i
                    i += 1
                    If i < n AndAlso (lineText(i) = "/"c OrElse lineText(i) = "?"c OrElse lineText(i) = "!"c) Then i += 1
                    While i < n AndAlso Not Char.IsWhiteSpace(lineText(i)) AndAlso lineText(i) <> ">"c AndAlso lineText(i) <> "/"c
                        i += 1
                    End While
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.Keyword))
                    Continue While
                End If
                If lineText(i) = ">"c OrElse (lineText(i) = "/"c AndAlso i + 1 < n AndAlso lineText(i + 1) = ">"c) Then
                    Dim len = If(lineText(i) = "/"c, 2, 1)
                    spans.Add(New SyntaxSpan(i, len, SyntaxTokenKind.Keyword))
                    i += len
                    Continue While
                End If
                If lineText(i) = """"c OrElse lineText(i) = "'"c Then
                    Dim q = lineText(i)
                    Dim start = i
                    i += 1
                    While i < n AndAlso lineText(i) <> q : i += 1 : End While
                    If i < n Then i += 1
                    spans.Add(New SyntaxSpan(start, i - start, SyntaxTokenKind.StringLiteral))
                    Continue While
                End If
                i += 1
            End While
            Return spans
        End Function

        Private Function IsIdentStart(ch As Char, spec As LanguageSpec) As Boolean
            Return Char.IsLetter(ch) OrElse ch = "_"c
        End Function

        Private Function IsIdentChar(ch As Char, spec As LanguageSpec) As Boolean
            If Char.IsLetterOrDigit(ch) OrElse ch = "_"c Then Return True
            If (spec.Name = "COBOL" OrElse spec.Name = "POWERSHELL") AndAlso ch = "-"c Then Return True
            Return False
        End Function

        Private Function IsPowerShellCmdlet(word As String) As Boolean
            Dim dash = word.IndexOf("-"c)
            If dash <= 0 OrElse dash >= word.Length - 1 Then Return False
            Dim verb = word.Substring(0, dash)
            Return {"Get", "Set", "New", "Remove", "Add", "Clear", "Copy", "Move", "Write", "Read", "Out", "Select", "Where", "ForEach", "Sort", "Group", "Format", "Import", "Export", "Invoke", "Start", "Stop", "Test", "ConvertTo", "ConvertFrom", "Join", "Split", "Resolve", "Update", "Measure"}.Any(Function(v) v.Equals(verb, StringComparison.OrdinalIgnoreCase))
        End Function

        Private Function StartsWithAt(text As String, index As Integer, value As String, caseSensitive As Boolean) As Boolean
            If index + value.Length > text.Length Then Return False
            Dim comp = If(caseSensitive, StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase)
            Return String.Compare(text, index, value, 0, value.Length, comp) = 0
        End Function

        Private Function MakeSet(caseSensitive As Boolean, ParamArray items As String()) As HashSet(Of String)
            Return New HashSet(Of String)(items, If(caseSensitive, StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase))
        End Function

        Private Sub Register(spec As LanguageSpec, ParamArray extensions As String())
            _languages(spec.Name) = spec
            For Each ext In extensions
                _extMap(ext.ToLowerInvariant()) = spec.Name
            Next
        End Sub

        Private Sub RegisterAllLanguages()
            ' --- Bash / Shell ---
            Register(New LanguageSpec() With {
                .Name = "BASH",
                .CaseSensitive = True,
                .LineComments = {"#"},
                .SupportsDollarVars = True,
                .SupportsDashFlags = True,
                .SupportsBacktickStrings = True,
                .Keywords = MakeSet(True, "if", "then", "else", "elif", "fi", "for", "in", "do", "done", "while", "until", "case", "esac", "function", "select", "return", "exit", "break", "continue", "local", "export", "readonly", "declare", "typeset", "unset", "shift", "trap", "source", "eval", "exec"),
                .TypesOrBuiltins = MakeSet(True, "echo", "printf", "read", "cd", "pwd", "ls", "grep", "sed", "awk", "find", "xargs", "cat", "head", "tail", "cut", "sort", "uniq", "wc", "tr", "tee", "chmod", "chown", "mkdir", "rm", "cp", "mv", "ln", "curl", "wget", "tar", "gzip", "test", "true", "false", "set", "shopt", "alias")
            }, ".sh", ".bash", ".zsh", ".ksh", ".bashrc", ".profile")

            ' --- Windows Batch (.bat / .cmd) ---
            Register(New LanguageSpec() With {
                .Name = "BATCH",
                .CaseSensitive = False,
                .SpecialMode = "BATCH",
                .SupportsPercentVars = True,
                .Keywords = MakeSet(False, "IF", "ELSE", "NOT", "EXIST", "DEFINED", "ERRORLEVEL", "EQU", "NEQ", "LSS", "LEQ", "GTR", "GEQ", "FOR", "IN", "DO", "GOTO", "CALL", "EXIT", "SET", "SETLOCAL", "ENDLOCAL", "ENABLEDELAYEDEXPANSION", "SHIFT", "PAUSE", "ECHO", "OFF", "ON"),
                .TypesOrBuiltins = MakeSet(False, "CD", "CHDIR", "DIR", "COPY", "XCOPY", "ROBOCOPY", "MOVE", "DEL", "ERASE", "RD", "RMDIR", "MD", "MKDIR", "REN", "RENAME", "TYPE", "FIND", "FINDSTR", "START", "TITLE", "COLOR", "CLS", "PUSHD", "POPD", "PATH", "WHERE", "CHOICE", "TIMEOUT", "REG", "SC", "NET", "TASKKILL")
            }, ".bat", ".cmd")

            ' --- PowerShell ---
            Register(New LanguageSpec() With {
                .Name = "POWERSHELL",
                .CaseSensitive = False,
                .LineComments = {"#"},
                .BlockCommentStart = "<#",
                .BlockCommentEnd = "#>",
                .SupportsDollarVars = True,
                .SupportsDashFlags = True,
                .Keywords = MakeSet(False, "function", "filter", "param", "begin", "process", "end", "if", "elseif", "else", "switch", "default", "for", "foreach", "in", "while", "do", "until", "break", "continue", "return", "try", "catch", "finally", "throw", "trap", "class", "enum", "using", "module", "workflow", "parallel", "sequence", "inlinescript", "exit", "data", "dynamicparam"),
                .TypesOrBuiltins = MakeSet(False, "true", "false", "null", "string", "int", "bool", "array", "hashtable", "pscustomobject", "void", "object", "datetime", "scriptblock", "echo", "cd", "dir", "ls", "cat", "rm", "cp", "mv", "pwd", "cls", "ps", "kill")
            }, ".ps1", ".psm1", ".psd1")

            ' --- VB.NET ---
            Register(New LanguageSpec() With {
                .Name = "VB",
                .CaseSensitive = False,
                .LineComments = {"'"},
                .Keywords = MakeSet(False, "Imports", "Namespace", "End", "Module", "Class", "Structure", "Interface", "Enum", "Public", "Private", "Protected", "Friend", "Shared", "ReadOnly", "WriteOnly", "Const", "Dim", "As", "New", "Sub", "Function", "Property", "Get", "Set", "Return", "If", "Then", "Else", "ElseIf", "Select", "Case", "For", "To", "Step", "Next", "Each", "In", "While", "Do", "Loop", "Until", "Try", "Catch", "Finally", "Throw", "Using", "With", "Overrides", "Overridable", "MustOverride", "Inherits", "Implements", "Partial", "ByVal", "ByRef", "Optional", "ParamArray", "And", "AndAlso", "Or", "OrElse", "Not", "Xor", "Mod", "Is", "IsNot", "Nothing", "True", "False", "Me", "MyBase", "Async", "Await", "AddHandler", "RemoveHandler", "RaiseEvent", "Event", "Continue", "Exit"),
                .TypesOrBuiltins = MakeSet(False, "Integer", "Long", "Short", "Byte", "Boolean", "String", "Char", "Double", "Single", "Decimal", "Object", "Date", "DateTime", "List", "Dictionary", "HashSet", "Console", "Math", "Path", "File", "Directory")
            }, ".vb", ".vbs")

            ' --- C# ---
            Register(New LanguageSpec() With {
                .Name = "CSHARP",
                .CaseSensitive = True,
                .LineComments = {"//"},
                .BlockCommentStart = "/*",
                .BlockCommentEnd = "*/",
                .Keywords = MakeSet(True, "using", "namespace", "class", "struct", "record", "interface", "enum", "public", "private", "protected", "internal", "static", "readonly", "const", "var", "new", "void", "return", "if", "else", "switch", "case", "default", "for", "foreach", "in", "while", "do", "break", "continue", "try", "catch", "finally", "throw", "async", "await", "override", "virtual", "abstract", "sealed", "partial", "this", "base", "null", "true", "false", "get", "set", "init", "ref", "out", "params", "is", "as", "typeof", "nameof"),
                .TypesOrBuiltins = MakeSet(True, "int", "long", "short", "byte", "bool", "string", "char", "double", "float", "decimal", "object", "dynamic", "Task", "List", "Dictionary", "Console", "String")
            }, ".cs")

            ' --- C / C++ ---
            Register(New LanguageSpec() With {
                .Name = "C",
                .CaseSensitive = True,
                .LineComments = {"//"},
                .BlockCommentStart = "/*",
                .BlockCommentEnd = "*/",
                .Keywords = MakeSet(True, "if", "else", "switch", "case", "default", "for", "while", "do", "break", "continue", "return", "goto", "struct", "union", "enum", "typedef", "static", "extern", "const", "volatile", "inline", "sizeof", "class", "public", "private", "protected", "virtual", "override", "template", "typename", "namespace", "using", "new", "delete", "try", "catch", "throw", "nullptr", "true", "false", "auto", "constexpr"),
                .TypesOrBuiltins = MakeSet(True, "void", "char", "short", "int", "long", "float", "double", "signed", "unsigned", "bool", "size_t", "uint8_t", "uint16_t", "uint32_t", "uint64_t", "int32_t", "int64_t", "FILE", "std", "string", "vector")
            }, ".c", ".h", ".cpp", ".hpp", ".cc", ".cxx")

            ' --- Python ---
            Register(New LanguageSpec() With {
                .Name = "PYTHON",
                .CaseSensitive = True,
                .LineComments = {"#"},
                .Keywords = MakeSet(True, "def", "class", "if", "elif", "else", "for", "in", "while", "break", "continue", "return", "yield", "import", "from", "as", "pass", "try", "except", "finally", "raise", "with", "lambda", "and", "or", "not", "is", "None", "True", "False", "global", "nonlocal", "assert", "del", "async", "await", "match", "case"),
                .TypesOrBuiltins = MakeSet(True, "print", "len", "range", "int", "str", "float", "bool", "list", "dict", "set", "tuple", "open", "enumerate", "zip", "map", "filter", "isinstance", "type", "self", "super")
            }, ".py", ".pyw")

            ' --- JavaScript / TypeScript ---
            Register(New LanguageSpec() With {
                .Name = "JS",
                .CaseSensitive = True,
                .LineComments = {"//"},
                .BlockCommentStart = "/*",
                .BlockCommentEnd = "*/",
                .SupportsBacktickStrings = True,
                .Keywords = MakeSet(True, "function", "const", "let", "var", "if", "else", "switch", "case", "default", "for", "of", "in", "while", "do", "break", "continue", "return", "class", "extends", "new", "this", "super", "import", "export", "from", "try", "catch", "finally", "throw", "async", "await", "typeof", "instanceof", "null", "undefined", "true", "false", "interface", "type", "enum", "public", "private", "readonly"),
                .TypesOrBuiltins = MakeSet(True, "console", "Promise", "Array", "Object", "Map", "Set", "String", "Number", "Boolean", "JSON", "Math", "Date", "window", "document", "process")
            }, ".js", ".ts", ".jsx", ".tsx", ".mjs", ".cjs")

            ' --- Java ---
            Register(New LanguageSpec() With {
                .Name = "JAVA",
                .CaseSensitive = True,
                .LineComments = {"//"},
                .BlockCommentStart = "/*",
                .BlockCommentEnd = "*/",
                .Keywords = MakeSet(True, "package", "import", "public", "private", "protected", "class", "interface", "enum", "extends", "implements", "static", "final", "abstract", "synchronized", "void", "return", "if", "else", "switch", "case", "default", "for", "while", "do", "break", "continue", "new", "this", "super", "try", "catch", "finally", "throw", "throws", "null", "true", "false", "instanceof"),
                .TypesOrBuiltins = MakeSet(True, "int", "long", "short", "byte", "boolean", "char", "double", "float", "String", "Object", "System", "List", "Map", "Set")
            }, ".java")

            ' --- COBOL ---
            Register(New LanguageSpec() With {
                .Name = "COBOL",
                .CaseSensitive = False,
                .SpecialMode = "COBOL",
                .LineComments = {"*>"},
                .Keywords = MakeSet(False, "IDENTIFICATION", "ENVIRONMENT", "DATA", "PROCEDURE", "DIVISION", "SECTION", "PROGRAM-ID", "WORKING-STORAGE", "LOCAL-STORAGE", "LINKAGE", "FILE", "FD", "SD", "PIC", "PICTURE", "VALUE", "OCCURS", "REDEFINES", "COMP", "COMP-3", "MOVE", "TO", "FROM", "ADD", "SUBTRACT", "MULTIPLY", "DIVIDE", "COMPUTE", "IF", "THEN", "ELSE", "END-IF", "EVALUATE", "WHEN", "OTHER", "END-EVALUATE", "PERFORM", "UNTIL", "VARYING", "TIMES", "END-PERFORM", "CALL", "USING", "RETURNING", "DISPLAY", "ACCEPT", "OPEN", "CLOSE", "READ", "WRITE", "REWRITE", "STOP", "RUN", "GOBACK", "EXIT", "COPY", "EXEC", "SQL", "CICS", "END-EXEC", "NOT", "AND", "OR", "ZERO", "ZEROS", "SPACE", "SPACES", "HIGH-VALUES", "LOW-VALUES"),
                .TypesOrBuiltins = MakeSet(False, "INPUT", "OUTPUT", "I-O", "EXTEND", "GIVING", "REMAINDER", "ROUNDED", "INTO", "BY", "REFERENCE", "CONTENT", "LENGTH", "FUNCTION")
            }, ".cob", ".cbl", ".cpy")

            ' --- JCL ---
            Register(New LanguageSpec() With {
                .Name = "JCL",
                .CaseSensitive = False,
                .SpecialMode = "JCL",
                .Keywords = MakeSet(False, "JOB", "EXEC", "DD", "PROC", "PEND", "SET", "IF", "THEN", "ELSE", "ENDIF", "INCLUDE", "JCLLIB", "OUTPUT", "CNTL", "ENDCNTL"),
                .TypesOrBuiltins = MakeSet(False, "PGM", "DSN", "DSNAME", "DISP", "SPACE", "DCB", "UNIT", "VOL", "SYSOUT", "SYSIN", "SYSPRINT", "STEPLIB", "JOBLIB", "COND", "REGION", "TIME", "CLASS", "MSGCLASS", "MSGLEVEL", "NOTIFY", "PARM", "LRECL", "BLKSIZE", "RECFM", "SHR", "NEW", "OLD", "MOD", "CATLG", "DELETE", "KEEP", "PASS")
            }, ".jcl", ".proc")

            ' --- REXX ---
            Register(New LanguageSpec() With {
                .Name = "REXX",
                .CaseSensitive = False,
                .LineComments = {"--"},
                .BlockCommentStart = "/*",
                .BlockCommentEnd = "*/",
                .Keywords = MakeSet(False, "ADDRESS", "ARG", "CALL", "DO", "DROP", "ELSE", "END", "EXIT", "EXPOSE", "FOREVER", "IF", "INTERPRET", "ITERATE", "LEAVE", "NOP", "NUMERIC", "OPTIONS", "OTHERWISE", "PARSE", "PROCEDURE", "PULL", "PUSH", "QUEUE", "RETURN", "SAY", "SELECT", "SIGNAL", "THEN", "TO", "TRACE", "UNTIL", "UPPER", "VAR", "WHEN", "WHILE", "WITH"),
                .TypesOrBuiltins = MakeSet(False, "ISREDIT", "ISPEXEC", "TSO", "SYSCALL", "SUBSTR", "LENGTH", "POS", "WORD", "WORDS", "STRIP", "LEFT", "RIGHT", "COPIES", "TRANSLATE", "DATATYPE", "VALUE", "RC", "RESULT", "SIGL")
            }, ".rex", ".rexx", ".exec")

            ' --- Assembler (HLASM / ASM) ---
            Register(New LanguageSpec() With {
                .Name = "ASM",
                .CaseSensitive = False,
                .LineComments = {";", "*"},
                .Keywords = MakeSet(False, "CSECT", "DSECT", "RSECT", "USING", "DROP", "EQU", "DC", "DS", "ORG", "LTORG", "END", "ENTRY", "EXTRN", "MACRO", "MEND", "MEXIT", "AIF", "AGO", "ANOP", "GBLA", "GBLB", "GBLC", "LCLA", "LCLB", "LCLC", "SETA", "SETB", "SETC", "MOV", "ADD", "SUB", "JMP", "JE", "JNE", "CALL", "RET", "PUSH", "POP", "CMP"),
                .TypesOrBuiltins = MakeSet(False, "L", "LA", "LR", "ST", "STM", "LM", "BALR", "BASR", "BR", "B", "BE", "BNE", "BH", "BL", "MVC", "CLC", "CLI", "MVI", "SR", "XR", "AR", "LAE", "SVC", "WTO", "GET", "PUT", "OPEN", "CLOSE")
            }, ".asm", ".s", ".hlasm", ".mac")

            ' --- SQL ---
            Register(New LanguageSpec() With {
                .Name = "SQL",
                .CaseSensitive = False,
                .LineComments = {"--"},
                .BlockCommentStart = "/*",
                .BlockCommentEnd = "*/",
                .Keywords = MakeSet(False, "SELECT", "FROM", "WHERE", "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE", "CREATE", "ALTER", "DROP", "TABLE", "VIEW", "INDEX", "JOIN", "INNER", "LEFT", "RIGHT", "OUTER", "FULL", "ON", "AS", "AND", "OR", "NOT", "IN", "IS", "NULL", "LIKE", "BETWEEN", "EXISTS", "GROUP", "BY", "HAVING", "ORDER", "ASC", "DESC", "LIMIT", "TOP", "DISTINCT", "UNION", "ALL", "CASE", "WHEN", "THEN", "ELSE", "END", "BEGIN", "COMMIT", "ROLLBACK", "TRANSACTION", "PRIMARY", "KEY", "FOREIGN", "REFERENCES"),
                .TypesOrBuiltins = MakeSet(False, "INT", "INTEGER", "BIGINT", "SMALLINT", "VARCHAR", "CHAR", "NVARCHAR", "TEXT", "DECIMAL", "NUMERIC", "FLOAT", "DATE", "TIMESTAMP", "BOOLEAN", "COUNT", "SUM", "AVG", "MIN", "MAX", "COALESCE")
            }, ".sql")

            ' --- XML / HTML ---
            Register(New LanguageSpec() With {
                .Name = "XML",
                .CaseSensitive = False,
                .SpecialMode = "XML",
                .Keywords = MakeSet(False),
                .TypesOrBuiltins = MakeSet(False)
            }, ".xml", ".html", ".htm", ".xaml", ".vbproj", ".csproj", ".props", ".targets", ".slnx", ".config", ".svg")

            ' --- JSON ---
            Register(New LanguageSpec() With {
                .Name = "JSON",
                .CaseSensitive = True,
                .Keywords = MakeSet(True, "true", "false", "null"),
                .TypesOrBuiltins = MakeSet(True)
            }, ".json")

            ' --- YAML ---
            Register(New LanguageSpec() With {
                .Name = "YAML",
                .CaseSensitive = True,
                .LineComments = {"#"},
                .Keywords = MakeSet(True, "true", "false", "null", "yes", "no", "on", "off"),
                .TypesOrBuiltins = MakeSet(True)
            }, ".yml", ".yaml")
        End Sub
    End Module
End Namespace
