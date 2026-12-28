Imports Terminal.Gui.Drawing
Imports TuiAttr = Terminal.Gui.Drawing.Attribute

Namespace UI
    ''' <summary>
    ''' Classic IBM 3270 / ISPF color scheme on a black terminal background.
    ''' </summary>
    Public Module IspfTheme
        Public ReadOnly HeaderAttr As New TuiAttr(ColorName16.Cyan, ColorName16.Black)
        Public ReadOnly TitleModeAttr As New TuiAttr(ColorName16.White, ColorName16.Black)
        Public ReadOnly ShortMsgAttr As New TuiAttr(ColorName16.BrightYellow, ColorName16.Black)
        Public ReadOnly LongMsgAttr As New TuiAttr(ColorName16.White, ColorName16.Red)
        Public ReadOnly PromptAttr As New TuiAttr(ColorName16.Cyan, ColorName16.Black)
        Public ReadOnly InputAttr As New TuiAttr(ColorName16.BrightYellow, ColorName16.Black)
        Public ReadOnly PrefixAttr As New TuiAttr(ColorName16.Green, ColorName16.Black)
        Public ReadOnly PrefixPendingAttr As New TuiAttr(ColorName16.BrightYellow, ColorName16.Black)
        Public ReadOnly PrefixChangedAttr As New TuiAttr(ColorName16.BrightCyan, ColorName16.Black)
        Public ReadOnly PrefixErrorAttr As New TuiAttr(ColorName16.White, ColorName16.Red)
        Public ReadOnly PrefixLabelAttr As New TuiAttr(ColorName16.BrightYellow, ColorName16.Black)
        Public ReadOnly DataAttr As New TuiAttr(ColorName16.BrightGreen, ColorName16.Black)
        Public ReadOnly BannerAttr As New TuiAttr(ColorName16.Blue, ColorName16.Black)
        Public ReadOnly SpecialLineAttr As New TuiAttr(ColorName16.Yellow, ColorName16.Black)
        Public ReadOnly ExcludedAttr As New TuiAttr(ColorName16.Cyan, ColorName16.Black)
        Public ReadOnly HexAttr As New TuiAttr(ColorName16.Gray, ColorName16.Black)
        Public ReadOnly MatchHighlightAttr As New TuiAttr(ColorName16.Black, ColorName16.BrightYellow)
        Public ReadOnly CursorAttr As New TuiAttr(ColorName16.Black, ColorName16.BrightGreen)
        Public ReadOnly PfBarAttr As New TuiAttr(ColorName16.Cyan, ColorName16.Black)
        Public ReadOnly CommentAttr As New TuiAttr(ColorName16.Cyan, ColorName16.Black)
        Public ReadOnly KeywordAttr As New TuiAttr(ColorName16.BrightMagenta, ColorName16.Black)
        Public ReadOnly TypeAttr As New TuiAttr(ColorName16.BrightCyan, ColorName16.Black)
        Public ReadOnly StringAttr As New TuiAttr(ColorName16.BrightYellow, ColorName16.Black)
        Public ReadOnly NumberAttr As New TuiAttr(ColorName16.BrightRed, ColorName16.Black)
        Public ReadOnly VariableAttr As New TuiAttr(ColorName16.White, ColorName16.Black)
        Public ReadOnly PreprocessorAttr As New TuiAttr(ColorName16.Yellow, ColorName16.Black)
        Public ReadOnly OperatorAttr As New TuiAttr(ColorName16.Gray, ColorName16.Black)
    End Module
End Namespace
