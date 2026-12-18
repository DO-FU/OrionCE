using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace OrionCE.Models
{
    public sealed record KeyDef(string Id, string Label, string DefCombo);

    public static class KeyBind
    {
        public static IReadOnlyList<KeyDef> All { get; } = new[]
        {
            new KeyDef("new_tab", "Nueva pestaña", "Ctrl+T"),
            new KeyDef("close_tab", "Cerrar pestaña actual", "Ctrl+W"),
            new KeyDef("reopen_tab", "Reabrir pestaña cerrada", "Ctrl+Shift+T"),
            new KeyDef("focus_url", "Enfocar barra de direcciones", "Ctrl+L"),
            new KeyDef("find_page", "Buscar en la página", "Ctrl+F"),
            new KeyDef("reload", "Recargar página", "Ctrl+R"),
            new KeyDef("downloads", "Abrir descargas", "Ctrl+J"),
            new KeyDef("history", "Abrir historial", "Ctrl+H"),
            new KeyDef("bookmarks", "Abrir marcadores", "Ctrl+Shift+O"),
            new KeyDef("settings", "Abrir configuración", "Ctrl+,"),
            new KeyDef("extensions", "Abrir extensiones", "Ctrl+Shift+E"),
            new KeyDef("toggle_side", "Mostrar / ocultar barra lateral", "Ctrl+B"),
            new KeyDef("toggle_chat", "Abrir / cerrar panel de Chat IA", "Ctrl+Shift+A"),
            new KeyDef("fullscreen", "Pantalla completa", "F11"),
            new KeyDef("devtools", "Herramientas de desarrollador", "F12")
        };

        public static string DefaultFor(string id)
        {
            foreach (KeyDef d in All)
            {
                if (string.Equals(d.Id, id, StringComparison.Ordinal))
                    return d.DefCombo;
            }
            return string.Empty;
        }

        public static bool Matches(string? combo, ModifierKeys mods, Key key)
        {
            if (string.IsNullOrWhiteSpace(combo)) return false;
            string cur = Format(mods, key);
            return !string.IsNullOrEmpty(cur)
                && string.Equals(combo.Trim(), cur, StringComparison.OrdinalIgnoreCase);
        }

        public static string Format(ModifierKeys mods, Key key)
        {
            Key k = key == Key.System ? Key.None : key;
            if (IsModifierKey(k) || k == Key.None) return string.Empty;

            bool isFn = k >= Key.F1 && k <= Key.F24;
            bool hasCmd = (mods & (ModifierKeys.Control | ModifierKeys.Alt)) != 0;
            if (!hasCmd && !isFn) return string.Empty;

            string pfx = string.Empty;
            if ((mods & ModifierKeys.Control) != 0) pfx += "Ctrl+";
            if ((mods & ModifierKeys.Alt) != 0) pfx += "Alt+";
            if ((mods & ModifierKeys.Shift) != 0) pfx += "Shift+";

            string kn = KeyName(k);
            return string.IsNullOrEmpty(kn) ? string.Empty : pfx + kn;
        }

        private static bool IsModifierKey(Key k) =>
            k is Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin;

        private static string KeyName(Key k)
        {
            if (k >= Key.D0 && k <= Key.D9)
                return ((char)('0' + (k - Key.D0))).ToString();
            if (k >= Key.NumPad0 && k <= Key.NumPad9)
                return "Num" + (k - Key.NumPad0);
            return k switch
            {
                Key.OemComma => ",",
                Key.OemPeriod => ".",
                Key.OemMinus => "-",
                Key.OemPlus => "+",
                Key.Return => "Enter",
                Key.Escape => "Esc",
                _ => k.ToString()
            };
        }
    }
}
