using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// The look of every Grammar Chat window. Colors come from <see cref="ThemeSettings"/>, so you can edit them.
/// Colors and style values are pushed per window and popped again, so other plugins are never restyled.
/// </summary>
internal static class Theme
{
    // Accents.
    public static Vector4 Cyan { get; private set; }
    public static Vector4 Blue { get; private set; }
    public static Vector4 Violet { get; private set; }
    public static Vector4 Magenta { get; private set; }

    // Text.
    public static Vector4 Bright { get; private set; }
    public static Vector4 Body { get; private set; }
    public static Vector4 Dim { get; private set; }

    // Surfaces.
    public static Vector4 Background;
    private static Vector4 WindowBg;
    private static Vector4 Panel;
    private static Vector4 Frame;
    private static Vector4 Edge;

    private static (ImGuiCol Col, Vector4 Color)[] Colors = [];
    private static (ImGuiStyleVar Var, float Value)[] FloatVars = BuildFloatVars();
    private static (ImGuiStyleVar Var, Vector2 Value)[] VectorVars = BuildVectorVars();

    static Theme() => Configure(new ThemeSettings());

    public static Vector4 A(Vector4 color, float alpha) => new(color.X, color.Y, color.Z, alpha);

    public static uint U(Vector4 color) => ImGui.GetColorU32(color);

    /// <summary>Linear mix: 0 gives a, 1 gives b.</summary>
    public static Vector4 Mix(Vector4 a, Vector4 b, float t) => new(
        a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, 1f);

    public static Vector4 FromHex(string hex, Vector4 fallback)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return fallback;
        return new Vector4(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
    }

    public static string ToHex(Vector3 color) =>
        $"#{(int)Math.Round(Math.Clamp(color.X, 0f, 1f) * 255):X2}{(int)Math.Round(Math.Clamp(color.Y, 0f, 1f) * 255):X2}{(int)Math.Round(Math.Clamp(color.Z, 0f, 1f) * 255):X2}";

    /// <summary>Rebuilds every color from your settings. Call again whenever they change.</summary>
    public static void Configure(ThemeSettings settings)
    {
        var defaults = new ThemeSettings();
        Cyan = FromHex(settings.Highlight, FromHex(defaults.Highlight, Vector4.One));
        Blue = FromHex(settings.Secondary, FromHex(defaults.Secondary, Vector4.One));
        Violet = FromHex(settings.Main, FromHex(defaults.Main, Vector4.One));
        Magenta = FromHex(settings.Alert, FromHex(defaults.Alert, Vector4.One));
        Background = FromHex(settings.Background, FromHex(defaults.Background, Vector4.One));

        // Text is near white with a hint of the main color, and the dim text sits between that and the main color.
        Bright = Mix(Vector4.One, Violet, 0.04f);
        Body = Mix(Vector4.One, Violet, 0.10f);
        Dim = Mix(Body, Violet, 0.45f);

        WindowBg = A(Background, 0.97f);
        Panel = Mix(Background, Violet, 0.08f);
        Frame = Mix(Background, Violet, 0.14f);
        Edge = A(Mix(Background, Violet, 0.55f), 0.55f);
        Colors = BuildColors();
    }

    // Colors are looked up by name so a renamed enum member in a future ImGui build is skipped instead of breaking the plugin.
    private static (ImGuiCol, Vector4)[] BuildColors()
    {
        var list = new List<(ImGuiCol, Vector4)>();

        void Add(Vector4 color, params string[] names)
        {
            foreach (var name in names)
            {
                if (!Enum.TryParse<ImGuiCol>(name, out var col) || !Enum.IsDefined(col)) continue;
                list.Add((col, color));
                return;
            }
        }

        Vector4 Shade(float t) => Mix(Background, Violet, t);

        Add(Body, "Text");
        Add(Dim with { W = 0.85f }, "TextDisabled");
        Add(WindowBg, "WindowBg");
        Add(Panel, "ChildBg");
        Add(A(Shade(0.05f), 0.98f), "PopupBg");
        Add(Edge, "Border");
        Add(new Vector4(0f, 0f, 0f, 0f), "BorderShadow");

        Add(Frame, "FrameBg");
        Add(Shade(0.22f), "FrameBgHovered");
        Add(Shade(0.30f), "FrameBgActive");

        Add(Shade(0.07f), "TitleBg");
        Add(Shade(0.26f), "TitleBgActive");
        Add(A(WindowBg, 0.9f), "TitleBgCollapsed");
        Add(Panel, "MenuBarBg");

        Add(A(Shade(0.02f), 0.6f), "ScrollbarBg");
        Add(A(Shade(0.55f), 0.8f), "ScrollbarGrab");
        Add(A(Shade(0.75f), 0.9f), "ScrollbarGrabHovered");
        Add(Cyan, "ScrollbarGrabActive");

        Add(Cyan, "CheckMark");
        Add(Mix(Blue, Vector4.One, 0.15f), "SliderGrab");
        Add(Magenta, "SliderGrabActive");

        Add(Shade(0.45f), "Button");
        Add(Shade(0.68f), "ButtonHovered");
        Add(Shade(0.88f), "ButtonActive");

        Add(A(Shade(0.50f), 0.55f), "Header");
        Add(A(Shade(0.72f), 0.70f), "HeaderHovered");
        Add(A(Shade(0.90f), 0.85f), "HeaderActive");

        Add(A(Shade(0.55f), 0.50f), "Separator");
        Add(Violet, "SeparatorHovered");
        Add(Cyan, "SeparatorActive");

        Add(A(Shade(0.65f), 0.30f), "ResizeGrip");
        Add(A(Shade(0.80f), 0.65f), "ResizeGripHovered");
        Add(Cyan, "ResizeGripActive");

        // Tab color names changed between ImGui versions, so each has fallbacks.
        Add(Shade(0.18f), "Tab");
        Add(Shade(0.70f), "TabHovered");
        Add(Shade(0.48f), "TabSelected", "TabActive");
        Add(Cyan, "TabSelectedOverline");
        Add(Shade(0.10f), "TabDimmed", "TabUnfocused");
        Add(Shade(0.30f), "TabDimmedSelected", "TabUnfocusedActive");

        Add(Shade(0.26f), "TableHeaderBg");
        Add(A(Shade(0.55f), 0.60f), "TableBorderStrong");
        Add(A(Shade(0.42f), 0.35f), "TableBorderLight");
        Add(new Vector4(0f, 0f, 0f, 0f), "TableRowBg");
        Add(A(Violet, 0.06f), "TableRowBgAlt");

        Add(A(Blue, 0.38f), "TextSelectedBg");
        Add(Magenta, "DragDropTarget");
        Add(Cyan, "NavCursor", "NavHighlight");
        return list.ToArray();
    }

    private static (ImGuiStyleVar, float)[] BuildFloatVars()
    {
        var list = new List<(ImGuiStyleVar, float)>();

        void Add(string name, float value)
        {
            if (Enum.TryParse<ImGuiStyleVar>(name, out var v) && Enum.IsDefined(v)) list.Add((v, value));
        }

        Add("WindowRounding", 10f);
        Add("ChildRounding", 8f);
        Add("PopupRounding", 8f);
        Add("FrameRounding", 6f);
        Add("GrabRounding", 6f);
        Add("TabRounding", 6f);
        Add("ScrollbarRounding", 8f);
        Add("WindowBorderSize", 1f);
        Add("ChildBorderSize", 1f);
        Add("PopupBorderSize", 1f);
        Add("FrameBorderSize", 1f);
        return list.ToArray();
    }

    private static (ImGuiStyleVar, Vector2)[] BuildVectorVars()
    {
        var list = new List<(ImGuiStyleVar, Vector2)>();

        void Add(string name, Vector2 value)
        {
            if (Enum.TryParse<ImGuiStyleVar>(name, out var v) && Enum.IsDefined(v)) list.Add((v, value));
        }

        Add("WindowPadding", new Vector2(14f, 12f));
        Add("FramePadding", new Vector2(10f, 6f));
        Add("ItemSpacing", new Vector2(10f, 8f));
        Add("ItemInnerSpacing", new Vector2(8f, 6f));
        return list.ToArray();
    }

    /// <summary>Applies the theme until the returned scope is disposed. Call before Begin, dispose after End.</summary>
    public static ThemeScope Push()
    {
        foreach (var (col, color) in Colors) ImGui.PushStyleColor(col, color);
        foreach (var (v, value) in FloatVars) ImGui.PushStyleVar(v, value);
        foreach (var (v, value) in VectorVars) ImGui.PushStyleVar(v, value);
        return new ThemeScope(Colors.Length, FloatVars.Length + VectorVars.Length);
    }

    // ---- Drawing helpers -------------------------------------------------------------------------------------

    /// <summary>A soft inner glow along the window edge, plus an optional neon line across the top.</summary>
    public static void InnerGlow(bool topLine, float rounding = 10f)
    {
        var dl = ImGui.GetWindowDrawList();
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        dl.PushClipRect(min, max, false); // The title bar and borders are outside the normal clip area.
        for (var i = 0; i < 3; i++)
        {
            var inset = 1f + i;
            dl.AddRect(min + new Vector2(inset), max - new Vector2(inset),
                U(A(Violet, 0.24f - 0.07f * i)), Math.Max(rounding - inset, 0f), ImDrawFlags.None, 1f);
        }

        if (topLine)
        {
            var from = min + new Vector2(rounding, 1f);
            var to = new Vector2(max.X - rounding, min.Y + 3f);
            dl.AddRectFilledMultiColor(from, to, U(Cyan), U(Magenta), U(Magenta), U(Cyan));
        }

        dl.PopClipRect();
    }

    /// <summary>The header strip of the main window: name, a short line, and a status pill.</summary>
    public static void Banner(string subtitle, string pill, Vector4 pillColor, bool pulse)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        const float height = 52f;
        var max = pos + new Vector2(width, height);

        dl.AddRectFilledMultiColor(pos, max,
            U(A(Violet, 0.46f)), U(A(Blue, 0.22f)), U(A(Cyan, 0.10f)), U(A(Violet, 0.26f)));

        // Neon title: colored offsets behind the white text give it a glow.
        var title = pos + new Vector2(16f, 8f);
        const string name = "GRAMMAR CHAT";
        dl.AddText(title + new Vector2(1.5f, 1f), U(A(Magenta, 0.60f)), name);
        dl.AddText(title + new Vector2(-1.5f, 0f), U(A(Cyan, 0.50f)), name);
        dl.AddText(title, U(Bright), name);
        dl.AddText(title + new Vector2(0f, 19f), U(Dim), subtitle);

        var textSize = ImGui.CalcTextSize(pill);
        var pillSize = new Vector2(textSize.X + 32f, textSize.Y + 8f);
        var pillPos = new Vector2(max.X - pillSize.X - 14f, pos.Y + (height - pillSize.Y) / 2f);
        var radius = pillSize.Y / 2f;
        dl.AddRectFilled(pillPos, pillPos + pillSize, U(A(pillColor, 0.16f)), radius, ImDrawFlags.None);
        dl.AddRect(pillPos, pillPos + pillSize, U(A(pillColor, 0.85f)), radius, ImDrawFlags.None, 1f);
        var dot = pulse ? 0.40f + 0.60f * (0.5f + 0.5f * (float)Math.Sin(ImGui.GetTime() * 6.0)) : 1f;
        dl.AddCircleFilled(pillPos + new Vector2(13f, pillSize.Y / 2f), 3.5f, U(A(pillColor, dot)), 12);
        dl.AddText(pillPos + new Vector2(23f, 4f), U(pillColor), pill);

        ImGui.Dummy(new Vector2(width, height));

        // Gradient underline with a short fade below it.
        var lineTop = new Vector2(pos.X, max.Y);
        dl.AddRectFilledMultiColor(lineTop, lineTop + new Vector2(width, 2f), U(Cyan), U(Magenta), U(Magenta), U(Cyan));
        dl.AddRectFilledMultiColor(lineTop + new Vector2(0f, 2f), lineTop + new Vector2(width, 9f),
            U(A(Cyan, 0.20f)), U(A(Magenta, 0.20f)), U(A(Magenta, 0f)), U(A(Cyan, 0f)));
        ImGui.Dummy(new Vector2(0f, 4f));
    }

    /// <summary>A section title with a neon accent bar and a fading rule.</summary>
    public static void Section(string title)
    {
        ImGui.Spacing();
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var h = ImGui.GetTextLineHeight();
        dl.AddRectFilledMultiColor(new Vector2(p.X, p.Y + 1f), new Vector2(p.X + 3f, p.Y + h - 1f),
            U(Cyan), U(Cyan), U(Violet), U(Violet));

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 11f);
        ImGui.PushStyleColor(ImGuiCol.Text, Cyan);
        ImGui.TextUnformatted(title.ToUpperInvariant());
        ImGui.PopStyleColor();

        var line = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        dl.AddRectFilledMultiColor(line, line + new Vector2(width, 1f),
            U(A(Cyan, 0.70f)), U(A(Violet, 0.05f)), U(A(Violet, 0.05f)), U(A(Cyan, 0.70f)));
        ImGui.Dummy(new Vector2(0f, 3f));
    }

    /// <summary>A highlighted note: tinted panel, accent bar on the left, wrapped text.</summary>
    public static void Notice(Vector4 accent, string text)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;

        ImGui.BeginGroup();
        ImGui.Indent(12f);
        ImGui.TextWrapped(text);
        ImGui.Unindent(12f);
        ImGui.EndGroup();

        var end = ImGui.GetItemRectMax();
        var min = start - new Vector2(0f, 4f);
        var max = new Vector2(start.X + width, end.Y + 4f);
        dl.AddRectFilled(min, max, U(A(accent, 0.09f)), 6f, ImDrawFlags.None);
        dl.AddRect(min, max, U(A(accent, 0.45f)), 6f, ImDrawFlags.None, 1f);
        dl.AddRectFilled(min + new Vector2(0f, 5f), new Vector2(min.X + 3f, max.Y - 5f), U(accent), 2f, ImDrawFlags.None);
        ImGui.Dummy(new Vector2(0f, 4f));
    }

    /// <summary>A small summary card: a label above a big colored value.</summary>
    public static void StatCard(string label, string value, Vector4 accent, float width)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 60f);
        dl.AddRectFilled(p, p + size, U(Panel), 8f, ImDrawFlags.None);
        dl.AddRect(p, p + size, U(A(accent, 0.55f)), 8f, ImDrawFlags.None, 1f);
        dl.AddRectFilled(p + new Vector2(0f, 12f), p + new Vector2(3f, size.Y - 12f), U(accent), 2f, ImDrawFlags.None);
        dl.AddText(p + new Vector2(14f, 9f), U(Dim), label.ToUpperInvariant());
        dl.AddText(p + new Vector2(15f, 31f), U(A(accent, 0.45f)), value);
        dl.AddText(p + new Vector2(14f, 31f), U(accent), value);
        ImGui.Dummy(size);
    }

    /// <summary>Subdued wrapped text for explanations.</summary>
    public static void Hint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Dim);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>The main action: a bright violet button.</summary>
    public static bool PrimaryButton(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Mix(Background, Violet, 0.80f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Mix(Violet, Vector4.One, 0.10f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Mix(Violet, Vector4.One, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.Border, A(Cyan, 0.55f));
        var clicked = ImGui.Button(label);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>A tooltip that wraps, so long text never runs off the screen.</summary>
    public static void Tip(string text) => ImGui.SetTooltip(Plugin.WrappedText(text, 420f));

    /// <summary>A lesser action: a thin outline and a faint fill, as tall as the boxes next to it.</summary>
    public static bool Quiet(string label, bool on = false, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, A(Violet, on ? 0.50f : 0.14f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, A(Violet, on ? 0.60f : 0.42f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, A(Violet, 0.70f));
        ImGui.PushStyleColor(ImGuiCol.Border, on ? A(Cyan, 0.70f) : A(Violet, 0.45f));
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>A destructive action: magenta.</summary>
    public static bool DangerButton(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Mix(Background, Magenta, 0.50f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Mix(Background, Magenta, 0.80f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Mix(Magenta, Vector4.One, 0.15f));
        ImGui.PushStyleColor(ImGuiCol.Border, A(Magenta, 0.60f));
        var clicked = ImGui.Button(label);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>A suggestion button with a cyan outline.</summary>
    public static bool Chip(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Mix(Background, Blue, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Mix(Background, Violet, 0.58f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Mix(Background, Violet, 0.82f));
        ImGui.PushStyleColor(ImGuiCol.Border, A(Cyan, 0.65f));
        ImGui.PushStyleColor(ImGuiCol.Text, Bright);
        var clicked = ImGui.Button(label);
        ImGui.PopStyleColor(5);
        return clicked;
    }
}

/// <summary>Pops what <see cref="Theme.Push"/> pushed.</summary>
internal readonly struct ThemeScope(int colors, int vars) : IDisposable
{
    public void Dispose()
    {
        ImGui.PopStyleVar(vars);
        ImGui.PopStyleColor(colors);
    }
}
