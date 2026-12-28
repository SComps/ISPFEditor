Imports System.Text
Imports System.Text.RegularExpressions

Namespace Search
    Public Enum SearchStringKind
        Text        ' Case-insensitive (default or T'...')
        Character   ' Case-sensitive (C'...')
        Hex         ' Hex bytes (X'...')
        Picture     ' Picture string (P'...')
        Regex       ' Case-insensitive regex (R'...')
        RegexCase   ' Case-sensitive regex (RC'...')
    End Enum

    Public Enum SearchDirection
        [Next]
        Prev
        First
        Last
        All
    End Enum

    Public Enum MatchBoundary
        Chars
        Prefix
        Suffix
        Word
    End Enum

    Public Enum ExcludeFilter
        Any
        ExcludedOnly
        NonExcludedOnly
    End Enum

    Public Class SearchStringSpec
        Public Property Kind As SearchStringKind = SearchStringKind.Text
        Public Property Pattern As String = String.Empty
        Public Property RawToken As String = String.Empty
    End Class

    Public Class SearchOptions
        Public Property FindSpec As SearchStringSpec
        Public Property ReplaceSpec As SearchStringSpec
        Public Property Direction As SearchDirection = SearchDirection.Next
        Public Property Boundary As MatchBoundary = MatchBoundary.Chars
        Public Property ExcludeMode As ExcludeFilter = ExcludeFilter.Any
        Public Property Col1 As Integer = 0 ' 1-based; 0 means use bounds
        Public Property Col2 As Integer = 0 ' 1-based; 0 means use bounds (or exact col1 if col1>0)
        Public Property StartLabel As String = String.Empty
        Public Property EndLabel As String = String.Empty
    End Class

    Public Structure MatchSpan
        Public Property StartIndex As Integer ' 0-based
        Public Property Length As Integer

        Public Sub New(startIndex As Integer, length As Integer)
            Me.StartIndex = startIndex
            Me.Length = length
        End Sub
    End Structure

    Public Module SearchEngine
        ''' <summary>
        ''' Splits an ISPF command string into tokens while preserving quoted strings
        ''' and prefixed string literals like C'Abc', P'###', X'0D0A', R'[a-z]+'.
        ''' </summary>
        Public Function TokenizeArguments(input As String) As List(Of String)
            Dim tokens As New List(Of String)()
            If String.IsNullOrWhiteSpace(input) Then Return tokens

            Dim i As Integer = 0
            Dim n As Integer = input.Length
            While i < n
                While i < n AndAlso Char.IsWhiteSpace(input(i))
                    i += 1
                End While
                If i >= n Then Exit While

                Dim startIdx = i
                ' Check for prefixed string literal: T'...', C'...', X'...', P'...', R'...', RC'...'
                Dim quoteChar As Char = ControlChars.NullChar
                If (input(i) = "'"c OrElse input(i) = """"c) Then
                    quoteChar = input(i)
                    i += 1
                ElseIf i + 1 < n AndAlso "TCXPRtcxpr".Contains(input(i)) AndAlso (input(i + 1) = "'"c OrElse input(i + 1) = """"c) Then
                    quoteChar = input(i + 1)
                    i += 2
                ElseIf i + 2 < n AndAlso Char.ToUpperInvariant(input(i)) = "R"c AndAlso Char.ToUpperInvariant(input(i + 1)) = "C"c AndAlso (input(i + 2) = "'"c OrElse input(i + 2) = """"c) Then
                    quoteChar = input(i + 2)
                    i += 3
                End If

                If quoteChar <> ControlChars.NullChar Then
                    While i < n
                        If input(i) = quoteChar Then
                            If i + 1 < n AndAlso input(i + 1) = quoteChar Then
                                ' Escaped doubled quote inside string
                                i += 2
                            Else
                                i += 1
                                Exit While
                            End If
                        Else
                            i += 1
                        End If
                    End While
                    tokens.Add(input.Substring(startIdx, i - startIdx))
                Else
                    While i < n AndAlso Not Char.IsWhiteSpace(input(i))
                        i += 1
                    End While
                    tokens.Add(input.Substring(startIdx, i - startIdx))
                End If
            End While

            Return tokens
        End Function

        Public Function ParseStringSpec(token As String, Optional previousSpec As SearchStringSpec = Nothing) As SearchStringSpec
            If token = "*" AndAlso previousSpec IsNot Nothing Then
                Return previousSpec
            End If

            Dim spec As New SearchStringSpec() With {.RawToken = token}
            If String.IsNullOrEmpty(token) Then Return spec

            Dim prefixLen As Integer = 0
            Dim kind As SearchStringKind = SearchStringKind.Text
            Dim quoteChar As Char = ControlChars.NullChar

            If token.Length >= 2 AndAlso (token(0) = "'"c OrElse token(0) = """"c) Then
                quoteChar = token(0)
                prefixLen = 1
            ElseIf token.Length >= 3 AndAlso (token(1) = "'"c OrElse token(1) = """"c) Then
                quoteChar = token(1)
                prefixLen = 2
                Select Case Char.ToUpperInvariant(token(0))
                    Case "T"c : kind = SearchStringKind.Text
                    Case "C"c : kind = SearchStringKind.Character
                    Case "X"c : kind = SearchStringKind.Hex
                    Case "P"c : kind = SearchStringKind.Picture
                    Case "R"c : kind = SearchStringKind.Regex
                    Case Else
                        quoteChar = ControlChars.NullChar
                        prefixLen = 0
                End Select
            ElseIf token.Length >= 4 AndAlso Char.ToUpperInvariant(token(0)) = "R"c AndAlso Char.ToUpperInvariant(token(1)) = "C"c AndAlso (token(2) = "'"c OrElse token(2) = """"c) Then
                quoteChar = token(2)
                prefixLen = 3
                kind = SearchStringKind.RegexCase
            End If

            spec.Kind = kind
            If quoteChar <> ControlChars.NullChar Then
                Dim inner = token.Substring(prefixLen)
                If inner.EndsWith(quoteChar) Then
                    inner = inner.Substring(0, inner.Length - 1)
                End If
                inner = inner.Replace(New String(quoteChar, 2), quoteChar.ToString())
                spec.Pattern = inner
            Else
                spec.Pattern = token
            End If

            Return spec
        End Function

        Public Function ParseOptions(args As List(Of String), expectReplace As Boolean, previousFind As SearchStringSpec, ByRef errorMessage As String) As SearchOptions
            errorMessage = String.Empty
            Dim opts As New SearchOptions()
            Dim idx As Integer = 0

            If args.Count = 0 Then
                errorMessage = "Missing search string."
                Return Nothing
            End If

            opts.FindSpec = ParseStringSpec(args(idx), previousFind)
            If opts.FindSpec Is Nothing OrElse String.IsNullOrEmpty(opts.FindSpec.Pattern) Then
                errorMessage = "Invalid or empty search string."
                Return Nothing
            End If
            idx += 1

            If expectReplace Then
                If idx >= args.Count Then
                    errorMessage = "Missing replacement string."
                    Return Nothing
                End If
                opts.ReplaceSpec = ParseStringSpec(args(idx), Nothing)
                idx += 1
            End If

            While idx < args.Count
                Dim tok = args(idx)
                Dim upper = tok.ToUpperInvariant()
                Dim colNum As Integer

                Select Case upper
                    Case "NEXT" : opts.Direction = SearchDirection.Next
                    Case "PREV" : opts.Direction = SearchDirection.Prev
                    Case "FIRST" : opts.Direction = SearchDirection.First
                    Case "LAST" : opts.Direction = SearchDirection.Last
                    Case "ALL" : opts.Direction = SearchDirection.All
                    Case "CHARS" : opts.Boundary = MatchBoundary.Chars
                    Case "PREFIX" : opts.Boundary = MatchBoundary.Prefix
                    Case "SUFFIX" : opts.Boundary = MatchBoundary.Suffix
                    Case "WORD" : opts.Boundary = MatchBoundary.Word
                    Case "X" : opts.ExcludeMode = ExcludeFilter.ExcludedOnly
                    Case "NX" : opts.ExcludeMode = ExcludeFilter.NonExcludedOnly
                    Case Else
                        If tok.StartsWith(".") Then
                            If String.IsNullOrEmpty(opts.StartLabel) Then
                                opts.StartLabel = upper
                            ElseIf String.IsNullOrEmpty(opts.EndLabel) Then
                                opts.EndLabel = upper
                            Else
                                errorMessage = $"Too many label parameters: {tok}"
                                Return Nothing
                            End If
                        ElseIf Integer.TryParse(tok, colNum) AndAlso colNum > 0 Then
                            If opts.Col1 = 0 Then
                                opts.Col1 = colNum
                            ElseIf opts.Col2 = 0 Then
                                opts.Col2 = colNum
                            Else
                                errorMessage = $"Too many column parameters: {tok}"
                                Return Nothing
                            End If
                        Else
                            errorMessage = $"Invalid parameter: {tok}"
                            Return Nothing
                        End If
                End Select
                idx += 1
            End While

            Return opts
        End Function

        Public Function FindMatchesInLine(lineText As String, spec As SearchStringSpec, boundary As MatchBoundary, startCol0 As Integer, endCol0Exclusive As Integer) As List(Of MatchSpan)
            Dim results As New List(Of MatchSpan)()
            If String.IsNullOrEmpty(lineText) OrElse spec Is Nothing OrElse String.IsNullOrEmpty(spec.Pattern) Then
                Return results
            End If

            Dim s = Math.Max(0, Math.Min(startCol0, lineText.Length))
            Dim e = Math.Max(s, Math.Min(endCol0Exclusive, lineText.Length))
            If e <= s Then Return results

            Select Case spec.Kind
                Case SearchStringKind.Text, SearchStringKind.Character
                    Dim comp = If(spec.Kind = SearchStringKind.Character, StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase)
                    Dim pos = s
                    While pos <= e - spec.Pattern.Length
                        Dim found = lineText.IndexOf(spec.Pattern, pos, e - pos, comp)
                        If found < 0 Then Exit While
                        If SatisfiesBoundary(lineText, found, spec.Pattern.Length, boundary) Then
                            results.Add(New MatchSpan(found, spec.Pattern.Length))
                            pos = found + Math.Max(1, spec.Pattern.Length)
                        Else
                            pos = found + 1
                        End If
                    End While

                Case SearchStringKind.Hex
                    Dim needle = DecodeHexString(spec.Pattern)
                    If needle Is Nothing OrElse needle.Length = 0 Then Return results
                    Dim pos = s
                    While pos <= e - needle.Length
                        Dim found = lineText.IndexOf(needle, pos, e - pos, StringComparison.Ordinal)
                        If found < 0 Then Exit While
                        If SatisfiesBoundary(lineText, found, needle.Length, boundary) Then
                            results.Add(New MatchSpan(found, needle.Length))
                            pos = found + Math.Max(1, needle.Length)
                        Else
                            pos = found + 1
                        End If
                    End While

                Case SearchStringKind.Picture
                    Dim patLen = spec.Pattern.Length
                    Dim pos = s
                    While pos <= e - patLen
                        If MatchesPictureAt(lineText, pos, spec.Pattern) AndAlso SatisfiesBoundary(lineText, pos, patLen, boundary) Then
                            results.Add(New MatchSpan(pos, patLen))
                            pos += Math.Max(1, patLen)
                        Else
                            pos += 1
                        End If
                    End While

                Case SearchStringKind.Regex, SearchStringKind.RegexCase
                    Dim rxOpts = If(spec.Kind = SearchStringKind.Regex, RegexOptions.IgnoreCase, RegexOptions.None)
                    Try
                        Dim rx As New Regex(spec.Pattern, rxOpts)
                        Dim subText = lineText.Substring(s, e - s)
                        For Each m As Match In rx.Matches(subText)
                            If m.Success AndAlso m.Length > 0 Then
                                Dim absStart = s + m.Index
                                If SatisfiesBoundary(lineText, absStart, m.Length, boundary) Then
                                    results.Add(New MatchSpan(absStart, m.Length))
                                End If
                            End If
                        Next
                    Catch
                        ' Invalid regex returns no matches
                    End Try
            End Select

            Return results
        End Function

        Public Function BuildReplacementText(matchedText As String, replaceSpec As SearchStringSpec) As String
            If replaceSpec Is Nothing Then Return String.Empty

            Select Case replaceSpec.Kind
                Case SearchStringKind.Hex
                    Return If(DecodeHexString(replaceSpec.Pattern), String.Empty)

                Case SearchStringKind.Picture
                    Dim sb As New StringBuilder()
                    For i = 0 To replaceSpec.Pattern.Length - 1
                        Dim pc = replaceSpec.Pattern(i)
                        Dim orig = If(i < matchedText.Length, matchedText(i), " "c)
                        Select Case pc
                            Case "="c : sb.Append(orig)
                            Case ">"c : sb.Append(Char.ToUpperInvariant(orig))
                            Case "<"c : sb.Append(Char.ToLowerInvariant(orig))
                            Case Else : sb.Append(pc)
                        End Select
                    Next
                    Return sb.ToString()

                Case Else
                    Return replaceSpec.Pattern
            End Select
        End Function

        Public Function DecodeHexString(hex As String) As String
            If String.IsNullOrEmpty(hex) OrElse (hex.Length Mod 2) <> 0 Then Return Nothing
            Dim bytes(hex.Length \ 2 - 1) As Byte
            For i = 0 To bytes.Length - 1
                Dim val As Byte
                If Not Byte.TryParse(hex.Substring(i * 2, 2), Globalization.NumberStyles.HexNumber, Globalization.CultureInfo.InvariantCulture, val) Then
                    Return Nothing
                End If
                bytes(i) = val
            Next
            Return Encoding.UTF8.GetString(bytes)
        End Function

        Private Function MatchesPictureAt(text As String, startIdx As Integer, picture As String) As Boolean
            For i = 0 To picture.Length - 1
                Dim ch = text(startIdx + i)
                Dim p = picture(i)
                Select Case p
                    Case "="c
                        ' Any character
                    Case "¬"c, "^"c
                        If ch = " "c Then Return False
                    Case "."c
                        ' Non-displayable (control char)
                        If Not Char.IsControl(ch) Then Return False
                    Case "#"c
                        If Not Char.IsDigit(ch) Then Return False
                    Case "-"c
                        If Char.IsDigit(ch) Then Return False
                    Case "@"c
                        If Not Char.IsLetter(ch) Then Return False
                    Case "<"c
                        If Not Char.IsLower(ch) Then Return False
                    Case ">"c
                        If Not Char.IsUpper(ch) Then Return False
                    Case "$"c
                        If Char.IsLetterOrDigit(ch) OrElse ch = " "c Then Return False
                    Case Else
                        If Char.ToUpperInvariant(ch) <> Char.ToUpperInvariant(p) Then Return False
                End Select
            Next
            Return True
        End Function

        Private Function SatisfiesBoundary(text As String, startIdx As Integer, length As Integer, boundary As MatchBoundary) As Boolean
            If boundary = MatchBoundary.Chars Then Return True

            Dim beforeIsWord = (startIdx > 0 AndAlso IsWordChar(text(startIdx - 1)))
            Dim endIdx = startIdx + length
            Dim afterIsWord = (endIdx < text.Length AndAlso IsWordChar(text(endIdx)))

            Select Case boundary
                Case MatchBoundary.Prefix
                    Return Not beforeIsWord
                Case MatchBoundary.Suffix
                    Return Not afterIsWord
                Case MatchBoundary.Word
                    Return Not beforeIsWord AndAlso Not afterIsWord
                Case Else
                    Return True
            End Select
        End Function

        Private Function IsWordChar(ch As Char) As Boolean
            Return Char.IsLetterOrDigit(ch) OrElse ch = "_"c
        End Function
    End Module
End Namespace
