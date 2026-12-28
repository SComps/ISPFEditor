Imports System.IO
Imports System.Text.Json

Namespace Models
    Public Class EditProfile
        Public Property Name As String = "DEFAULT"
        Public Property LeftBound As Integer = 1
        ''' <summary>
        ''' 1-based right bound. 0 means unlimited (full line width).
        ''' </summary>
        Public Property RightBound As Integer = 0
        Public Property Caps As Boolean = False
        Public Property Nulls As Boolean = True
        Public Property HexMode As Boolean = False
        Public Property ColsVisible As Boolean = False
        Public Property ProfileVisible As Boolean = True
        Public Property BoundsVisible As Boolean = False
        Public Property TabsVisible As Boolean = False
        Public Property MaskVisible As Boolean = False
        Public Property MaskText As String = String.Empty
        Public Property TabsLine As String = String.Empty
        Public Property NumberMode As Boolean = False
        Public Property AutoNum As Boolean = False
        Public Property AutoSave As Boolean = True
        Public Property Preserve As Boolean = True
        Public Property HideExcluded As Boolean = False
        Public Property HiliteMode As String = "AUTO"
        Public Property ScrollAmount As String = "CSR"
        Public Property PreviousScrollAmount As String = "CSR"
        Public Property ShowPfKeys As Boolean = True
        Public Property UseCrLf As Boolean = (Environment.NewLine = vbCrLf)

        Public Function EffectiveRightBound(lineLength As Integer) As Integer
            If RightBound > 0 Then
                Return RightBound
            End If
            Return Math.Max(lineLength, LeftBound)
        End Function

        Public Function FormatProfileLine() As String
            Dim capsStr = If(Caps, "CAPS ON", "CAPS OFF")
            Dim hexStr = If(HexMode, "HEX ON", "HEX OFF")
            Dim nullsStr = If(Nulls, "NULLS ON", "NULLS OFF")
            Dim numStr = If(NumberMode, "NUMBER ON", "NUMBER OFF")
            Dim saveStr = If(AutoSave, "AUTOSAVE ON", "AUTOSAVE OFF")
            Dim bndStr = If(RightBound > 0, $"BNDS {LeftBound} {RightBound}", $"BNDS {LeftBound} *")
            Return $"....{Name} (VARIABLE - UTF8)....{capsStr}....{hexStr}....{nullsStr}....{numStr}....{saveStr}....{bndStr}...."
        End Function

        Public Shared Function ProfileNameFromPath(filePath As String) As String
            If String.IsNullOrWhiteSpace(filePath) Then Return "DEFAULT"
            Dim ext = Path.GetExtension(filePath).TrimStart("."c).ToUpperInvariant()
            If String.IsNullOrEmpty(ext) Then Return "TEXT"
            Return ext
        End Function

        Public Shared Function GetProfileStorePath() As String
            Dim baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            If String.IsNullOrWhiteSpace(baseDir) Then
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            End If
            Return Path.Combine(baseDir, "ISPFEditor", "profiles.json")
        End Function

        Public Shared Function LoadForName(profileName As String) As EditProfile
            Dim key = If(String.IsNullOrWhiteSpace(profileName), "DEFAULT", profileName.ToUpperInvariant())
            Try
                Dim storePath = GetProfileStorePath()
                If File.Exists(storePath) Then
                    Dim dict = ReadProfilesFromJson(File.ReadAllText(storePath))
                    If dict.ContainsKey(key) Then
                        Return dict(key)
                    End If
                End If
            Catch
                ' Fall back to default profile if unreadable
            End Try
            Return New EditProfile() With {.Name = key}
        End Function

        Public Sub SaveToStore()
            Try
                Dim storePath = GetProfileStorePath()
                Dim dir = IO.Path.GetDirectoryName(storePath)
                If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then
                    Directory.CreateDirectory(dir)
                End If

                Dim dict As New Dictionary(Of String, EditProfile)(StringComparer.OrdinalIgnoreCase)
                If File.Exists(storePath) Then
                    Try
                        dict = ReadProfilesFromJson(File.ReadAllText(storePath))
                    Catch
                        dict = New Dictionary(Of String, EditProfile)(StringComparer.OrdinalIgnoreCase)
                    End Try
                End If
                dict(Me.Name.ToUpperInvariant()) = Me
                File.WriteAllText(storePath, WriteProfilesToJson(dict))
            Catch
                ' Non-fatal if profile store is not writable
            End Try
        End Sub

        ''' <summary>
        ''' Reflection-free JSON reader (100% Native AOT compatible).
        ''' </summary>
        Private Shared Function ReadProfilesFromJson(json As String) As Dictionary(Of String, EditProfile)
            Dim result As New Dictionary(Of String, EditProfile)(StringComparer.OrdinalIgnoreCase)
            Using doc = JsonDocument.Parse(json)
                If doc.RootElement.ValueKind <> JsonValueKind.Object Then Return result
                For Each prop In doc.RootElement.EnumerateObject()
                    If prop.Value.ValueKind <> JsonValueKind.Object Then Continue For
                    Dim el = prop.Value
                    Dim p As New EditProfile() With {.Name = prop.Name.ToUpperInvariant()}
                    p.LeftBound = GetInt(el, "LeftBound", p.LeftBound)
                    p.RightBound = GetInt(el, "RightBound", p.RightBound)
                    p.Caps = GetBool(el, "Caps", p.Caps)
                    p.Nulls = GetBool(el, "Nulls", p.Nulls)
                    p.HexMode = GetBool(el, "HexMode", p.HexMode)
                    p.ColsVisible = GetBool(el, "ColsVisible", p.ColsVisible)
                    p.ProfileVisible = GetBool(el, "ProfileVisible", p.ProfileVisible)
                    p.BoundsVisible = GetBool(el, "BoundsVisible", p.BoundsVisible)
                    p.TabsVisible = GetBool(el, "TabsVisible", p.TabsVisible)
                    p.MaskVisible = GetBool(el, "MaskVisible", p.MaskVisible)
                    p.MaskText = GetStr(el, "MaskText", p.MaskText)
                    p.TabsLine = GetStr(el, "TabsLine", p.TabsLine)
                    p.NumberMode = GetBool(el, "NumberMode", p.NumberMode)
                    p.AutoNum = GetBool(el, "AutoNum", p.AutoNum)
                    p.AutoSave = GetBool(el, "AutoSave", p.AutoSave)
                    p.Preserve = GetBool(el, "Preserve", p.Preserve)
                    p.HideExcluded = GetBool(el, "HideExcluded", p.HideExcluded)
                    p.HiliteMode = GetStr(el, "HiliteMode", p.HiliteMode)
                    p.ScrollAmount = GetStr(el, "ScrollAmount", p.ScrollAmount)
                    p.PreviousScrollAmount = GetStr(el, "PreviousScrollAmount", p.PreviousScrollAmount)
                    p.ShowPfKeys = GetBool(el, "ShowPfKeys", p.ShowPfKeys)
                    p.UseCrLf = GetBool(el, "UseCrLf", p.UseCrLf)
                    result(p.Name) = p
                Next
            End Using
            Return result
        End Function

        ''' <summary>
        ''' Reflection-free JSON writer (100% Native AOT compatible).
        ''' </summary>
        Private Shared Function WriteProfilesToJson(dict As Dictionary(Of String, EditProfile)) As String
            Using ms As New MemoryStream()
                Using writer As New Utf8JsonWriter(ms, New JsonWriterOptions() With {.Indented = True})
                    writer.WriteStartObject()
                    For Each kvp In dict
                        Dim p = kvp.Value
                        writer.WriteStartObject(kvp.Key)
                        writer.WriteString("Name", p.Name)
                        writer.WriteNumber("LeftBound", p.LeftBound)
                        writer.WriteNumber("RightBound", p.RightBound)
                        writer.WriteBoolean("Caps", p.Caps)
                        writer.WriteBoolean("Nulls", p.Nulls)
                        writer.WriteBoolean("HexMode", p.HexMode)
                        writer.WriteBoolean("ColsVisible", p.ColsVisible)
                        writer.WriteBoolean("ProfileVisible", p.ProfileVisible)
                        writer.WriteBoolean("BoundsVisible", p.BoundsVisible)
                        writer.WriteBoolean("TabsVisible", p.TabsVisible)
                        writer.WriteBoolean("MaskVisible", p.MaskVisible)
                        writer.WriteString("MaskText", If(p.MaskText, String.Empty))
                        writer.WriteString("TabsLine", If(p.TabsLine, String.Empty))
                        writer.WriteBoolean("NumberMode", p.NumberMode)
                        writer.WriteBoolean("AutoNum", p.AutoNum)
                        writer.WriteBoolean("AutoSave", p.AutoSave)
                        writer.WriteBoolean("Preserve", p.Preserve)
                        writer.WriteBoolean("HideExcluded", p.HideExcluded)
                        writer.WriteString("HiliteMode", If(p.HiliteMode, "AUTO"))
                        writer.WriteString("ScrollAmount", If(p.ScrollAmount, "CSR"))
                        writer.WriteString("PreviousScrollAmount", If(p.PreviousScrollAmount, "CSR"))
                        writer.WriteBoolean("ShowPfKeys", p.ShowPfKeys)
                        writer.WriteBoolean("UseCrLf", p.UseCrLf)
                        writer.WriteEndObject()
                    Next
                    writer.WriteEndObject()
                End Using
                Return Text.Encoding.UTF8.GetString(ms.ToArray())
            End Using
        End Function

        Private Shared Function GetInt(el As JsonElement, propName As String, fallback As Integer) As Integer
            Dim v As JsonElement
            If el.TryGetProperty(propName, v) AndAlso v.ValueKind = JsonValueKind.Number AndAlso v.TryGetInt32(fallback) Then
                Return fallback
            End If
            Return fallback
        End Function

        Private Shared Function GetBool(el As JsonElement, propName As String, fallback As Boolean) As Boolean
            Dim v As JsonElement
            If el.TryGetProperty(propName, v) AndAlso (v.ValueKind = JsonValueKind.True OrElse v.ValueKind = JsonValueKind.False) Then
                Return v.GetBoolean()
            End If
            Return fallback
        End Function

        Private Shared Function GetStr(el As JsonElement, propName As String, fallback As String) As String
            Dim v As JsonElement
            If el.TryGetProperty(propName, v) AndAlso v.ValueKind = JsonValueKind.String Then
                Return If(v.GetString(), fallback)
            End If
            Return fallback
        End Function
    End Class
End Namespace
