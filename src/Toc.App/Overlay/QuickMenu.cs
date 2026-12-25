using Toc.App.Pages;
using Toc.Core.Game;

namespace Toc.App.Overlay;

/// <summary>Menu rapide en jeu : favoris et sections au clavier, sans quitter la partie.</summary>
public sealed class QuickMenu(GameSession session)
{
    public sealed record Line(string Text, string Value, bool On, bool Enabled);

    /// <summary>Page ouverte : null pour l'accueil, 0 pour les favoris, puis une par section.</summary>
    int? _page;
    List<Mod> _mods = [];
    int _index, _homeIndex;
    static readonly Section[] Sections = Enum.GetValues<Section>();

    public bool IsOpen { get; private set; }
    public string Title => _page switch { null => "TOC", 0 => T("Favoris"), { } n => ModsPage.SectionName(Sections[n - 1]) };
    public string Help => _page is null ? T("Choisis une section. Tes favoris se règlent dans la fenêtre de TOC.") : _mods[_index] is { Ready: false, Blocked: { } why } ? why : _mods[_index].Help;
    public string Hint => T(_page is null ? "↑ ↓ choisir    Entrée ouvrir    Échap fermer"
        : _mods[_index].Kind == ModKind.Slider ? "← → régler    Entrée poser ou retirer    Échap retour"
        : _mods[_index].Kind == ModKind.Action ? "↑ ↓ choisir    Entrée lancer    Échap retour" : "↑ ↓ choisir    Entrée basculer    Échap retour");
    public int Index => _index;

    public void Open()
    {
        IsOpen = true;
        (_page, _index) = (null, _homeIndex);
    }

    public void Close() => IsOpen = false;

    public List<Line> Lines()
    {
        if (_page is null)
        {
            int fav = session.Mods.All.Count(m => m.Favorite);
            return [new(T("Favoris"), $"{fav}", session.Mods.All.Any(m => m.Favorite && m.IsActive), fav > 0), .. Sections.Select(s =>
            {
                int on = session.Mods.All.Count(m => m.Section == s && m.IsActive);
                return new Line(ModsPage.SectionName(s), on > 1 ? T($"{on} actifs") : on == 1 ? T("1 actif") : "", on > 0, true);
            })];
        }
        return [.. _mods.Select(m => new Line(m.Name, m.Kind switch
        {
            ModKind.Toggle => T(m.Enabled ? "activé" : "coupé"),
            ModKind.Slider => $"‹ {m.ValueText} ›",
            _ => T("lancer"),
        }, m.IsActive, m.Ready || m.Kind != ModKind.Action))];
    }

    public void Key(int vk)
    {
        if (!IsOpen) return;
        int count = _page is null ? Sections.Length + 1 : _mods.Count;
        switch (vk)
        {
            case 0x26: _index = (_index + count - 1) % Math.Max(count, 1); break;
            case 0x28: _index = (_index + 1) % Math.Max(count, 1); break;
            case 0x0D: Enter(); break;
            case 0x25: Nudge(-1); break;
            case 0x27: if (_page is null) Enter(); else Nudge(1); break;
            case 0x08 or 0x1B:
                if (_page is null) Close();
                else (_page, _index) = (null, _homeIndex);
                break;
        }
    }

    void Enter()
    {
        if (_page is null)
        {
            _homeIndex = _index;
            _mods = _index == 0 ? [.. session.Mods.All.Where(m => m.Favorite)] : [.. session.Mods.All.Where(m => m.Section == Sections[_index - 1])];
            if (_mods.Count == 0) return;
            (_page, _index) = (_index, 0);
            return;
        }
        var mod = _mods[_index];
        if (mod.Kind == ModKind.Action) _ = session.Run(mod);
        else mod.Switch();
    }

    void Nudge(int by)
    {
        if (_page is null) return;
        var mod = _mods[_index];
        if (mod.Kind == ModKind.Slider) mod.Value += by * mod.Step;
        else if (mod.Kind == ModKind.Toggle) mod.Enabled = by > 0;
    }
}
