Imports System.Text

Namespace EncodingSupport
    Public Enum FileEncodingKind
        Utf8
        EbcdicCp037
        EbcdicCp1047
    End Enum

    Public Enum EbcdicLineDelimiter
        Nel         ' 0x15 (z/OS USS / OpenEdition standard newline)
        Lf          ' 0x25 (EBCDIC LF)
        FixedRecord ' Fixed-length un-delimited records (e.g. LRECL=80)
    End Enum

    ''' <summary>
    ''' Pure, Native AOT-safe IBM EBCDIC CP037 and CP1047 encoder/decoder with auto-detection.
    ''' Supports both newline-delimited (0x15 NEL / 0x25 LF) and fixed-length (LRECL) mainframe files.
    ''' </summary>
    Public Module EbcdicCodec
        Private ReadOnly Cp037ToUni As UShort() = {
            &H0000US, &H0001US, &H0002US, &H0003US, &H009CUS, &H0009US, &H0086US, &H007FUS, &H0097US, &H008DUS, &H008EUS, &H000BUS, &H000CUS, &H000DUS, &H000EUS, &H000FUS,
            &H0010US, &H0011US, &H0012US, &H0013US, &H009DUS, &H0085US, &H0008US, &H0087US, &H0018US, &H0019US, &H0092US, &H008FUS, &H001CUS, &H001DUS, &H001EUS, &H001FUS,
            &H0080US, &H0081US, &H0082US, &H0083US, &H0084US, &H000AUS, &H0017US, &H001BUS, &H0088US, &H0089US, &H008AUS, &H008BUS, &H008CUS, &H0005US, &H0006US, &H0007US,
            &H0090US, &H0091US, &H0016US, &H0093US, &H0094US, &H0095US, &H0096US, &H0004US, &H0098US, &H0099US, &H009AUS, &H009BUS, &H0014US, &H0015US, &H009EUS, &H001AUS,
            &H0020US, &H00A0US, &H00E2US, &H00E4US, &H00E0US, &H00E1US, &H00E3US, &H00E5US, &H00E7US, &H00F1US, &H00A2US, &H002EUS, &H003CUS, &H0028US, &H002BUS, &H007CUS,
            &H0026US, &H00E9US, &H00EAUS, &H00EBUS, &H00E8US, &H00EDUS, &H00EEUS, &H00EFUS, &H00ECUS, &H00DFUS, &H0021US, &H0024US, &H002AUS, &H0029US, &H003BUS, &H00ACUS,
            &H002DUS, &H002FUS, &H00C2US, &H00C4US, &H00C0US, &H00C1US, &H00C3US, &H00C5US, &H00C7US, &H00D1US, &H00A6US, &H002CUS, &H0025US, &H005FUS, &H003EUS, &H003FUS,
            &H00F8US, &H00C9US, &H00CAUS, &H00CBUS, &H00C8US, &H00CDUS, &H00CEUS, &H00CFUS, &H00CCUS, &H0060US, &H003AUS, &H0023US, &H0040US, &H0027US, &H003DUS, &H0022US,
            &H00D8US, &H0061US, &H0062US, &H0063US, &H0064US, &H0065US, &H0066US, &H0067US, &H0068US, &H0069US, &H00ABUS, &H00BBUS, &H00F0US, &H00FDUS, &H00FEUS, &H00B1US,
            &H00B0US, &H006AUS, &H006BUS, &H006CUS, &H006DUS, &H006EUS, &H006FUS, &H0070US, &H0071US, &H0072US, &H00AAUS, &H00BAUS, &H00E6US, &H00B8US, &H00C6US, &H00A4US,
            &H00B5US, &H007EUS, &H0073US, &H0074US, &H0075US, &H0076US, &H0077US, &H0078US, &H0079US, &H007AUS, &H00A1US, &H00BFUS, &H00D0US, &H00DDUS, &H00DEUS, &H00AEUS,
            &H005EUS, &H00A3US, &H00A5US, &H00B7US, &H00A9US, &H00A7US, &H00B6US, &H00BCUS, &H00BDUS, &H00BEUS, &H005BUS, &H005DUS, &H00AFUS, &H00A8US, &H00B4US, &H00D7US,
            &H007BUS, &H0041US, &H0042US, &H0043US, &H0044US, &H0045US, &H0046US, &H0047US, &H0048US, &H0049US, &H00ADUS, &H00F4US, &H00F6US, &H00F2US, &H00F3US, &H00F5US,
            &H007DUS, &H004AUS, &H004BUS, &H004CUS, &H004DUS, &H004EUS, &H004FUS, &H0050US, &H0051US, &H0052US, &H00B9US, &H00FBUS, &H00FCUS, &H00F9US, &H00FAUS, &H00FFUS,
            &H005CUS, &H00F7US, &H0053US, &H0054US, &H0055US, &H0056US, &H0057US, &H0058US, &H0059US, &H005AUS, &H00B2US, &H00D4US, &H00D6US, &H00D2US, &H00D3US, &H00D5US,
            &H0030US, &H0031US, &H0032US, &H0033US, &H0034US, &H0035US, &H0036US, &H0037US, &H0038US, &H0039US, &H00B3US, &H00DBUS, &H00DCUS, &H00D9US, &H00DAUS, &H009FUS
        }

        Private ReadOnly Cp1047ToUni As UShort() = {
            &H0000US, &H0001US, &H0002US, &H0003US, &H009CUS, &H0009US, &H0086US, &H007FUS, &H0097US, &H008DUS, &H008EUS, &H000BUS, &H000CUS, &H000DUS, &H000EUS, &H000FUS,
            &H0010US, &H0011US, &H0012US, &H0013US, &H009DUS, &H000AUS, &H0008US, &H0087US, &H0018US, &H0019US, &H0092US, &H008FUS, &H001CUS, &H001DUS, &H001EUS, &H001FUS,
            &H0080US, &H0081US, &H0082US, &H0083US, &H0084US, &H0085US, &H0017US, &H001BUS, &H0088US, &H0089US, &H008AUS, &H008BUS, &H008CUS, &H0005US, &H0006US, &H0007US,
            &H0090US, &H0091US, &H0016US, &H0093US, &H0094US, &H0095US, &H0096US, &H0004US, &H0098US, &H0099US, &H009AUS, &H009BUS, &H0014US, &H0015US, &H009EUS, &H001AUS,
            &H0020US, &H00A0US, &H00E2US, &H00E4US, &H00E0US, &H00E1US, &H00E3US, &H00E5US, &H00E7US, &H00F1US, &H00A2US, &H002EUS, &H003CUS, &H0028US, &H002BUS, &H007CUS,
            &H0026US, &H00E9US, &H00EAUS, &H00EBUS, &H00E8US, &H00EDUS, &H00EEUS, &H00EFUS, &H00ECUS, &H00DFUS, &H0021US, &H0024US, &H002AUS, &H0029US, &H003BUS, &H005EUS,
            &H002DUS, &H002FUS, &H00C2US, &H00C4US, &H00C0US, &H00C1US, &H00C3US, &H00C5US, &H00C7US, &H00D1US, &H00A6US, &H002CUS, &H0025US, &H005FUS, &H003EUS, &H003FUS,
            &H00F8US, &H00C9US, &H00CAUS, &H00CBUS, &H00C8US, &H00CDUS, &H00CEUS, &H00CFUS, &H00CCUS, &H0060US, &H003AUS, &H0023US, &H0040US, &H0027US, &H003DUS, &H0022US,
            &H00D8US, &H0061US, &H0062US, &H0063US, &H0064US, &H0065US, &H0066US, &H0067US, &H0068US, &H0069US, &H00ABUS, &H00BBUS, &H00F0US, &H00FDUS, &H00FEUS, &H00B1US,
            &H00B0US, &H006AUS, &H006BUS, &H006CUS, &H006DUS, &H006EUS, &H006FUS, &H0070US, &H0071US, &H0072US, &H00AAUS, &H00BAUS, &H00E6US, &H00B8US, &H00C6US, &H00A4US,
            &H00B5US, &H007EUS, &H0073US, &H0074US, &H0075US, &H0076US, &H0077US, &H0078US, &H0079US, &H007AUS, &H00A1US, &H00BFUS, &H00D0US, &H005BUS, &H00DEUS, &H00AEUS,
            &H00ACUS, &H00A3US, &H00A5US, &H00B7US, &H00A9US, &H00A7US, &H00B6US, &H00BCUS, &H00BDUS, &H00BEUS, &H00DDUS, &H00A8US, &H00AFUS, &H005DUS, &H00B4US, &H00D7US,
            &H007BUS, &H0041US, &H0042US, &H0043US, &H0044US, &H0045US, &H0046US, &H0047US, &H0048US, &H0049US, &H00ADUS, &H00F4US, &H00F6US, &H00F2US, &H00F3US, &H00F5US,
            &H007DUS, &H004AUS, &H004BUS, &H004CUS, &H004DUS, &H004EUS, &H004FUS, &H0050US, &H0051US, &H0052US, &H00B9US, &H00FBUS, &H00FCUS, &H00F9US, &H00FAUS, &H00FFUS,
            &H005CUS, &H00F7US, &H0053US, &H0054US, &H0055US, &H0056US, &H0057US, &H0058US, &H0059US, &H005AUS, &H00B2US, &H00D4US, &H00D6US, &H00D2US, &H00D3US, &H00D5US,
            &H0030US, &H0031US, &H0032US, &H0033US, &H0034US, &H0035US, &H0036US, &H0037US, &H0038US, &H0039US, &H00B3US, &H00DBUS, &H00DCUS, &H00D9US, &H00DAUS, &H009FUS
        }

        Private ReadOnly UniToCp037 As New Dictionary(Of Char, Byte)(256)
        Private ReadOnly UniToCp1047 As New Dictionary(Of Char, Byte)(256)

        Sub New()
            For b = 0 To 255
                UniToCp037(ChrW(Cp037ToUni(b))) = CByte(b)
                UniToCp1047(ChrW(Cp1047ToUni(b))) = CByte(b)
            Next
        End Sub

        Public Function ByteToChar(b As Byte, kind As FileEncodingKind) As Char
            Select Case kind
                Case FileEncodingKind.EbcdicCp037 : Return ChrW(Cp037ToUni(b))
                Case FileEncodingKind.EbcdicCp1047 : Return ChrW(Cp1047ToUni(b))
                Case Else : Return ChrW(b)
            End Select
        End Function

        Public Function CharToByte(ch As Char, kind As FileEncodingKind) As Byte
            Dim b As Byte
            Select Case kind
                Case FileEncodingKind.EbcdicCp037
                    If UniToCp037.TryGetValue(ch, b) Then Return b
                    Return &H6F ' EBCDIC '?'
                Case FileEncodingKind.EbcdicCp1047
                    If UniToCp1047.TryGetValue(ch, b) Then Return b
                    Return &H6F ' EBCDIC '?'
                Case Else
                    Return CByte(AscW(ch) And &HFF)
            End Select
        End Function

        Public Function FormatEncodingLabel(kind As FileEncodingKind) As String
            Select Case kind
                Case FileEncodingKind.EbcdicCp037 : Return "CP037"
                Case FileEncodingKind.EbcdicCp1047 : Return "CP1047"
                Case Else : Return "UTF8"
            End Select
        End Function

        ''' <summary>
        ''' Heuristic to detect EBCDIC-encoded text files vs ASCII/UTF-8 files.
        ''' </summary>
        Public Function LooksLikeEbcdic(rawBytes As Byte()) As Boolean
            If rawBytes Is Nothing OrElse rawBytes.Length < 4 Then Return False

            ' UTF-8 BOM
            If rawBytes.Length >= 3 AndAlso rawBytes(0) = &HEF AndAlso rawBytes(1) = &HBB AndAlso rawBytes(2) = &HBF Then
                Return False
            End If

            Dim sampleLen = Math.Min(rawBytes.Length, 4096)
            Dim asciiScore As Integer = 0
            Dim ebcdicScore As Integer = 0
            Dim asciiSpaces As Integer = 0
            Dim ebcdicSpaces As Integer = 0
            Dim highBytes As Integer = 0

            For i = 0 To sampleLen - 1
                Dim b = rawBytes(i)
                If b >= &H80 Then highBytes += 1

                ' ASCII printable + CR/LF/TAB
                If (b >= &H20 AndAlso b <= &H7E) OrElse b = &H09 OrElse b = &H0A OrElse b = &H0D Then
                    asciiScore += 1
                    If b = &H20 Then asciiSpaces += 1
                End If

                ' Common EBCDIC text bytes: space (0x40), letters (0x81-0x89, 0x91-0x99, 0xA2-0xA9, 0xC1-0xC9, 0xD1-0xD9, 0xE2-0xE9),
                ' digits (0xF0-0xF9), NEL/LF (0x15, 0x25), CR (0x0D), common punctuation
                If b = &H40 Then
                    ebcdicScore += 2
                    ebcdicSpaces += 1
                ElseIf IsCommonEbcdicByte(b) Then
                    ebcdicScore += 1
                End If
            Next

            ' Standard ASCII/UTF-8 has very few high bytes or valid UTF-8 sequences with ASCII spaces
            If highBytes = 0 Then Return False

            ' Strong EBCDIC signal: high proportion of bytes decode cleanly as EBCDIC text,
            ' with EBCDIC spaces (0x40) outnumbering ASCII spaces (0x20) (handles space-padded LRECL=80 card images too)
            Dim ebcdicRatio = CDbl(ebcdicScore) / CDbl(sampleLen)
            Dim asciiRatio = CDbl(asciiScore) / CDbl(sampleLen)
            Dim highRatio = CDbl(highBytes) / CDbl(sampleLen)

            If ebcdicRatio > 0.85 AndAlso ebcdicScore > asciiScore Then
                If (highRatio > 0.15 AndAlso ebcdicSpaces >= asciiSpaces) OrElse (highRatio > 0.35 AndAlso asciiRatio < 0.6) Then
                    Return True
                End If
            End If

            Return False
        End Function

        Private Function IsCommonEbcdicByte(b As Byte) As Boolean
            If b = &H15 OrElse b = &H25 OrElse b = &H0D OrElse b = &H05 OrElse b = &H40 Then Return True
            If (b >= &H81 AndAlso b <= &H89) OrElse (b >= &H91 AndAlso b <= &H99) OrElse (b >= &HA2 AndAlso b <= &HA9) Then Return True
            If (b >= &HC1 AndAlso b <= &HC9) OrElse (b >= &HD1 AndAlso b <= &HD9) OrElse (b >= &HE2 AndAlso b <= &HE9) Then Return True
            If b >= &HF0 AndAlso b <= &HF9 Then Return True
            ' Common EBCDIC punctuation: . < ( + | & ! $ * ) ; - / , % _ > ? : # @ ' = "
            Select Case b
                Case &H4B, &H4C, &H4D, &H4E, &H4F, &H50, &H5A, &H5B, &H5C, &H5D, &H5E, &H5F,
                     &H60, &H61, &H6B, &H6C, &H6D, &H6E, &H6F, &H7A, &H7B, &H7C, &H7D, &H7E, &H7F,
                     &HAD, &HBD, &HBA, &HBB, &HC0, &HD0, &HE0
                    Return True
            End Select
            Return False
        End Function

        Public Function DecodeFile(rawBytes As Byte(),
                                   kind As FileEncodingKind,
                                   explicitLrecl As Integer,
                                   ByRef detectedDelimiter As EbcdicLineDelimiter,
                                   ByRef detectedLrecl As Integer) As List(Of String)
            Dim lines As New List(Of String)()
            detectedLrecl = explicitLrecl
            detectedDelimiter = EbcdicLineDelimiter.Nel

            If rawBytes Is Nothing OrElse rawBytes.Length = 0 Then
                lines.Add(String.Empty)
                Return lines
            End If

            ' 1. Explicit fixed record length (e.g. --lrecl 80)
            If explicitLrecl > 0 Then
                detectedDelimiter = EbcdicLineDelimiter.FixedRecord
                detectedLrecl = explicitLrecl
                Dim pos = 0
                While pos < rawBytes.Length
                    Dim len = Math.Min(explicitLrecl, rawBytes.Length - pos)
                    lines.Add(DecodeSegment(rawBytes, pos, len, kind))
                    pos += len
                End While
                Return lines
            End If

            ' 2. Detect newline-delimited EBCDIC (0x15 NEL or 0x25 LF)
            Dim nelCount As Integer = 0
            Dim lfCount As Integer = 0
            For Each b In rawBytes
                If b = &H15 Then nelCount += 1
                If b = &H25 Then lfCount += 1
            Next

            If nelCount > 0 OrElse lfCount > 0 Then
                Dim delimByte As Byte = If(nelCount >= lfCount, CByte(&H15), CByte(&H25))
                detectedDelimiter = If(delimByte = &H15, EbcdicLineDelimiter.Nel, EbcdicLineDelimiter.Lf)
                Dim start = 0
                For i = 0 To rawBytes.Length - 1
                    If rawBytes(i) = delimByte Then
                        Dim segLen = i - start
                        ' Strip optional EBCDIC CR (0x0D) immediately preceding delimiter
                        If segLen > 0 AndAlso rawBytes(start + segLen - 1) = &H0D Then
                            segLen -= 1
                        End If
                        lines.Add(DecodeSegment(rawBytes, start, segLen, kind))
                        start = i + 1
                    End If
                Next
                If start < rawBytes.Length Then
                    lines.Add(DecodeSegment(rawBytes, start, rawBytes.Length - start, kind))
                End If
                If lines.Count = 0 Then lines.Add(String.Empty)
                Return lines
            End If

            ' 3. No newlines present: if exact multiple of 80 bytes, treat as mainframe LRECL=80 fixed records!
            If (rawBytes.Length Mod 80) = 0 Then
                detectedDelimiter = EbcdicLineDelimiter.FixedRecord
                detectedLrecl = 80
                For pos = 0 To rawBytes.Length - 1 Step 80
                    lines.Add(DecodeSegment(rawBytes, pos, 80, kind))
                Next
                Return lines
            End If

            ' 4. Single-line fallback
            lines.Add(DecodeSegment(rawBytes, 0, rawBytes.Length, kind))
            Return lines
        End Function

        Public Function EncodeFile(lines As IEnumerable(Of String),
                                   kind As FileEncodingKind,
                                   delimiter As EbcdicLineDelimiter,
                                   lrecl As Integer) As Byte()
            Using ms As New IO.MemoryStream()
                Dim delimByte As Byte = If(delimiter = EbcdicLineDelimiter.Lf, CByte(&H25), CByte(&H15))
                For Each line In lines
                    Dim txt = If(line, String.Empty)
                    If delimiter = EbcdicLineDelimiter.FixedRecord AndAlso lrecl > 0 Then
                        Dim count = Math.Min(txt.Length, lrecl)
                        For i = 0 To count - 1
                            ms.WriteByte(CharToByte(txt(i), kind))
                        Next
                        ' Pad remaining bytes with EBCDIC space (0x40)
                        For pad = count To lrecl - 1
                            ms.WriteByte(&H40)
                        Next
                    Else
                        For Each ch In txt
                            ms.WriteByte(CharToByte(ch, kind))
                        Next
                        ms.WriteByte(delimByte)
                    End If
                Next
                Return ms.ToArray()
            End Using
        End Function

        Private Function DecodeSegment(rawBytes As Byte(), offset As Integer, length As Integer, kind As FileEncodingKind) As String
            If length <= 0 Then Return String.Empty
            Dim chars(length - 1) As Char
            For i = 0 To length - 1
                chars(i) = ByteToChar(rawBytes(offset + i), kind)
            Next
            Return New String(chars)
        End Function
    End Module
End Namespace
