namespace Nacre.Services;

/// <summary>Ce que le clavier demande au sélecteur Alt+Tab, à la vue d'ensemble ou à la recherche.</summary>
public enum KeyCommand
{
    None,
    /// <summary>Alt+Tab (avec Maj : en arrière) : le choix d'une fenêtre commence.</summary>
    Begin, BeginBack,
    Next, Previous, First, Last,
    /// <summary>Alt relâché, ou Entrée : on va à la fenêtre choisie.</summary>
    Pick,
    Cancel,
    /// <summary>Suppr : ferme la fenêtre choisie.</summary>
    CloseWindow,
    /// <summary>Windows + Tab.</summary>
    Overview,
    /// <summary>La touche Windows appuyée puis relâchée seule.</summary>
    WinAlone,
    /// <summary>Ctrl + Windows + ← / → : bureau virtuel voisin.</summary>
    DeskLeft, DeskRight,
    /// <summary>Ctrl + Windows + D : nouveau bureau ; Ctrl + Windows + F4 : fermer celui-ci.</summary>
    DeskNew, DeskClose,
    /// <summary>Windows + ← / → / ↑ / ↓ : ranger la fenêtre au premier plan.</summary>
    SnapLeft, SnapRight, SnapUp, SnapDown,
    /// <summary>Alt + F4 : la fenêtre devant va se fermer (laissée à Windows ; Nacre la photographie pour l'animer).</summary>
    CloseKey,
    /// <summary>Touches de volume du clavier : Nacre change le volume et montre son indicateur.</summary>
    VolumeUp, VolumeDown, VolumeMute,
    /// <summary>Ctrl + Windows + ↑ / ↓ : luminosité de l'écran.</summary>
    BrightUp, BrightDown,
    /// <summary>Impr écran ou Windows + Maj + S : l'outil de capture de Nacre.</summary>
    Capture,
    /// <summary>Windows + V : l'historique du presse-papiers de Nacre.</summary>
    Clipboard,
    /// <summary>Windows + E, ou la touche « Ordinateur » du clavier : l'explorateur de fichiers de Nacre.</summary>
    Files,
}

/// <summary>Ce qu'il faut faire d'une touche.</summary>
/// <param name="Swallow">Windows et l'appli devant ne la reçoivent pas.</param>
/// <param name="Mask">Glisser une touche « vide », pour que Windows voie un raccourci et pas Alt ou Windows seul.</param>
public readonly record struct KeyDecision(bool Swallow, bool Mask, KeyCommand Command);

/// <summary>
/// Les règles du clavier, sans Windows (pour les tests). Règle d'or : Alt, Maj, Ctrl et Windows ne sont <b>jamais</b>
/// retenus, donc aucun ne peut rester « coincé » ; seules les touches tapées pendant qu'on choisit une fenêtre le sont.
/// </summary>
/// <param name="isDown">La touche est-elle enfoncée en ce moment ? Windows le sait mieux que nous : une touche relâchée
/// sur l'écran de verrouillage ou devant une fenêtre administrateur ne passe pas par ici.</param>
/// <param name="leaveToWindows">Vrai quand l'Alt+Tab de Windows doit faire le travail (plein écran exclusif, Nacre bloqué).</param>
/// <param name="snapToWindows">Vrai quand Windows doit garder Windows + flèches et les touches des outils (jeu ou vidéo en plein écran).</param>
public sealed class KeyLogic(Func<int, bool> isDown, Func<bool> leaveToWindows, Func<bool>? snapToWindows = null)
{
    public const int Tab = 0x09, Enter = 0x0D, Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Escape = 0x1B, Space = 0x20, End = 0x23, Home = 0x24,
        Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Delete = 0x2E, D = 0x44, E = 0x45, S = 0x53, V = 0x56, F4 = 0x73,
        PrintScreen = 0x2C, VolumeMuteKey = 0xAD, VolumeDownKey = 0xAE, VolumeUpKey = 0xAF, ComputerKey = 0xB6, LWin = 0x5B, RWin = 0x5C,
        LShift = 0xA0, RShift = 0xA1, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5;

    public bool AltTab { get; set; }
    public bool Overview { get; set; }
    /// <summary>Raccourcis des bureaux virtuels (Ctrl + Windows + ← → D F4) par Nacre.</summary>
    public bool Desktops { get; set; }
    /// <summary>Windows + flèches rangent la fenêtre dans les places de Nacre.</summary>
    public bool Snap { get; set; }
    /// <summary>Touches de volume par Nacre (son indicateur à la place de celui de Windows).</summary>
    public bool Volume { get; set; }
    /// <summary>Ctrl + Windows + ↑ / ↓ règlent la luminosité de l'écran.</summary>
    public bool Brightness { get; set; }
    /// <summary>Impr écran et Windows + Maj + S ouvrent l'outil de capture de Nacre.</summary>
    public bool Capture { get; set; }
    /// <summary>Windows + V ouvre l'historique du presse-papiers de Nacre.</summary>
    public bool Clipboard { get; set; }
    /// <summary>Windows + E et la touche « Ordinateur » ouvrent l'explorateur de fichiers de Nacre.</summary>
    public bool Files { get; set; }
    /// <summary>Une fenêtre est en train d'être choisie (Alt enfoncé).</summary>
    public bool Choosing { get; private set; }

    private bool _winDown, _combo;
    /// <summary>
    /// Nacre a vu Alt s'enfoncer. Sinon, Alt a été pressé devant une fenêtre administrateur (Windows ne nous montre pas
    /// ses touches) : c'est l'Alt+Tab de Windows qui est ouvert, Nacre ne doit pas ouvrir le sien par-dessous.
    /// </summary>
    private bool _altSeen;
    private readonly HashSet<int> _held = new(); // touches retenues : leur relâchement l'est aussi

    private static bool IsAlt(int vk) => vk is Alt or LAlt or RAlt;
    private static bool IsWin(int vk) => vk is LWin or RWin;
    private static bool IsModifier(int vk) => IsWin(vk) || vk is Shift or Ctrl or (>= LShift and <= RCtrl);
    private static bool IsMedia(int vk) => vk is >= 0xA6 and <= 0xB7; // volume, lecture…

    /// <summary>Le choix est fini autrement que par le clavier (clic, autre fenêtre passée devant).</summary>
    public void Stop() => Choosing = false;

    public KeyDecision Key(int vk, bool down)
    {
        if (IsAlt(vk)) _altSeen = down;
        if (!down && _held.Remove(vk)) return new(true, false, KeyCommand.None);
        if (IsWin(vk)) return WinKey(down);
        if (down && _winDown) _combo = true; // Windows + une autre touche : un raccourci

        if (Choosing)
        {
            if (IsAlt(vk))
            {
                if (down) return default;
                Choosing = false;
                return new(false, true, KeyCommand.Pick);
            }
            // Alt a été relâché sans passer par ici (écran de verrouillage, fenêtre administrateur) : on abandonne
            if (!isDown(Alt)) { Choosing = false; return new(false, false, KeyCommand.Cancel); }
            // Windows n'a pas vu Tab : sans touche vide, « Alt + Maj » relâchés changeraient la langue du clavier
            if (!down && vk is (Shift or LShift or RShift)) return new(false, true, KeyCommand.None);
            if (!down || IsModifier(vk) || IsMedia(vk)) return default;
            _held.Add(vk);
            var command = vk switch
            {
                Tab => isDown(Shift) ? KeyCommand.Previous : KeyCommand.Next,
                Right or Down => KeyCommand.Next,
                Left or Up => KeyCommand.Previous,
                Home => KeyCommand.First,
                End => KeyCommand.Last,
                Delete => KeyCommand.CloseWindow,
                Enter or Space => KeyCommand.Pick,
                Escape => KeyCommand.Cancel,
                _ => KeyCommand.None,
            };
            if (command is KeyCommand.Pick or KeyCommand.Cancel) Choosing = false;
            return new(true, false, command);
        }

        if (down && Desktops && DeskKey(vk) is var desk && desk != KeyCommand.None && isDown(Ctrl) && (isDown(LWin) || isDown(RWin)) && !isDown(Alt) && !isDown(Shift))
        {
            if (_held.Contains(vk)) return new(true, false, KeyCommand.None); // touche gardée enfoncée : une seule fois
            if (leaveToWindows()) return default;
            _held.Add(vk);
            return new(true, true, desk); // touche vide : Windows voit un raccourci, pas « Windows seule »
        }

        // Windows + flèche, sans Ctrl (bureaux), Alt ni Maj (Maj : changer d'écran, c'est Windows)
        if (down && Snap && SnapKey(vk) is var snap && snap != KeyCommand.None && (isDown(LWin) || isDown(RWin)) && !isDown(Ctrl) && !isDown(Alt) && !isDown(Shift))
        {
            if (_held.Contains(vk)) return new(true, false, KeyCommand.None); // touche gardée enfoncée : une seule fois
            if (leaveToWindows() || snapToWindows?.Invoke() == true) return default;
            _held.Add(vk);
            return new(true, true, snap); // touche vide : Windows voit un raccourci, pas « Windows seule »
        }

        if (down && Tools(vk) is var tool && tool.Command != KeyCommand.None)
        {
            // Touche gardée enfoncée : le volume et la luminosité se répètent, la capture et l'historique ne s'ouvrent qu'une fois
            bool repeat = tool.Command is >= KeyCommand.VolumeUp and <= KeyCommand.BrightDown;
            if (_held.Contains(vk) && !repeat) return new(true, false, KeyCommand.None);
            // Jeu ou vidéo en plein écran, fenêtre administrateur, Nacre bloqué : Windows garde ces touches
            if (leaveToWindows() || snapToWindows?.Invoke() == true) return default;
            _held.Add(vk);
            return tool;
        }

        // Alt + F4 : Windows ferme la fenêtre, Nacre est seulement prévenu (jamais retenu)
        if (down && vk == F4 && isDown(Alt) && !isDown(Ctrl) && !isDown(LWin) && !isDown(RWin)) return new(false, false, KeyCommand.CloseKey);

        if (vk != Tab || !down || isDown(Ctrl)) return default; // Ctrl+Alt+Tab et AltGr+Tab restent à Windows
        bool alt = isDown(Alt), win = isDown(LWin) || isDown(RWin);
        if (alt == win || !(alt ? AltTab : Overview) || alt && !_altSeen) return default;
        if (win && _held.Contains(Tab)) return new(true, false, KeyCommand.None); // touche gardée enfoncée : on n'ouvre qu'une fois
        if (leaveToWindows()) return default;
        _held.Add(Tab);
        if (win) return new(true, true, KeyCommand.Overview);
        Choosing = true;
        return new(true, true, isDown(Shift) ? KeyCommand.BeginBack : KeyCommand.Begin);
    }

    /// <summary>Les touches des outils (volume, luminosité, capture, presse-papiers), modificateurs vérifiés.</summary>
    private KeyDecision Tools(int vk)
    {
        if (vk is not (VolumeUpKey or VolumeDownKey or VolumeMuteKey or Up or Down or PrintScreen or S or V or E or ComputerKey)) return default;
        bool ctrl = isDown(Ctrl), alt = isDown(Alt), shift = isDown(Shift), win = isDown(LWin) || isDown(RWin);
        return vk switch
        {
            VolumeUpKey when Volume => new(true, false, KeyCommand.VolumeUp),
            VolumeDownKey when Volume => new(true, false, KeyCommand.VolumeDown),
            VolumeMuteKey when Volume => new(true, false, KeyCommand.VolumeMute),
            Up when Brightness && ctrl && win && !alt && !shift => new(true, true, KeyCommand.BrightUp),
            Down when Brightness && ctrl && win && !alt && !shift => new(true, true, KeyCommand.BrightDown),
            // Impr écran seule (Alt + Impr écran : la fenêtre active dans le presse-papiers, c'est Windows)
            PrintScreen when Capture && !ctrl && !alt && !win => new(true, false, KeyCommand.Capture),
            S when Capture && win && shift && !ctrl && !alt => new(true, true, KeyCommand.Capture),
            V when Clipboard && win && !shift && !ctrl && !alt => new(true, true, KeyCommand.Clipboard),
            E when Files && win && !shift && !ctrl && !alt => new(true, true, KeyCommand.Files),
            ComputerKey when Files && !win && !shift && !ctrl && !alt => new(true, false, KeyCommand.Files),
            _ => default,
        };
    }

    private static KeyCommand DeskKey(int vk) => vk switch
    {
        Left => KeyCommand.DeskLeft,
        Right => KeyCommand.DeskRight,
        D => KeyCommand.DeskNew,
        F4 => KeyCommand.DeskClose,
        _ => KeyCommand.None,
    };

    private static KeyCommand SnapKey(int vk) => vk switch
    {
        Left => KeyCommand.SnapLeft,
        Right => KeyCommand.SnapRight,
        Up => KeyCommand.SnapUp,
        Down => KeyCommand.SnapDown,
        _ => KeyCommand.None,
    };

    private KeyDecision WinKey(bool down)
    {
        if (down)
        {
            if (!_winDown) _combo = false;
            _winDown = true;
            return default;
        }
        if (!_winDown) return default;
        _winDown = false;
        // Une touche vide juste avant le relâchement : Windows croit à un raccourci et n'ouvre pas Démarrer
        return _combo ? default : new(false, true, KeyCommand.WinAlone);
    }
}
