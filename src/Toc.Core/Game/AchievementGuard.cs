using Toc.Core.Unreal;

namespace Toc.Core.Game;

/// <summary>
/// Met en sommeil le gestionnaire de succès du jeu. Un succès Steam ne se reprend pas, et une mission jouée avec l'outil
/// en débloque sans qu'on le veuille (« terminer une mission sans tirer »…).
/// Toutes les fonctions de ce gestionnaire commencent par lire un octet « prêt », mis à 1 quand Steam a répondu :
/// le garder à 0 suffit, et le remettre à 1 rend tout comme avant.
/// </summary>
public sealed class AchievementGuard
{
    GameObject _system;
    int _at;
    bool _looked, _mine;

    /// <summary>Faux quand cet octet n'a pas été retrouvé dans la version du jeu lancée.</summary>
    public bool Works => _at != 0;

    /// <summary>Vrai quand les succès sont en ce moment bloqués par l'outil.</summary>
    public bool Holding => _mine;

    public void Forget() => (_system, _at, _looked, _mine) = (default, 0, false, false);

    public void Apply(GameContext g, bool on)
    {
        if (!_looked) (_looked, _at) = (true, FindFlag(g.Ue));
        if (_at == 0) return;
        if (_system.Ue is null || !_system.IsLive) (_system, _mine) = (g.First("AchievementSubsystem"), false);
        if (_system.IsNull) return;
        nint flag = _system.Address + _at;
        byte now = g.Ue.Mem.Read<byte>(flag);
        if (on && now == 1) _mine = g.Ue.Mem.Write<byte>(flag, 0) || _mine;
        else if (!on && _mine)
        {
            if (now == 0) g.Ue.Mem.Write<byte>(flag, 1);
            _mine = false;
        }
    }

    /// <summary>
    /// L'octet n'a pas de nom pour Unreal : on lit son emplacement dans la fonction du jeu qui le met à 1
    /// (mov word ptr [objet + décalage], 1).
    /// </summary>
    static int FindFlag(UeRuntime ue)
    {
        var cls = ue.FindClass("AchievementSubsystem");
        nint function = cls?.FindFuncAddress("QueryAchievementsAndStatsSuccess") ?? 0;
        if (function == 0) return 0;
        nint entry = ue.NativeCode(function);
        if (!Inside(entry) || ue.Mem.ReadBytes(entry, 0x100) is not { } stub) return 0;
        for (int i = 0; i + 5 <= stub.Length; i++)
        {
            if (stub[i] is not (0xE8 or 0xE9)) continue;
            nint target = entry + i + 5 + BitConverter.ToInt32(stub, i + 1);
            if (Inside(target) && ue.Mem.ReadBytes(target, 0x80) is { } body && ReadyOffset(body) is > 0 and var at && at < cls!.Size) return at;
        }
        return 0;

        bool Inside(nint a) => a > ue.Mem.ModuleBase && a < ue.Mem.ModuleBase + ue.Mem.ModuleSize - 0x200;
    }

    /// <summary>Décalage écrit par « mov word ptr [registre + décalage], 1 », ou 0.</summary>
    public static int ReadyOffset(ReadOnlySpan<byte> code)
    {
        for (int k = 0; k + 9 <= code.Length; k++)
            if (code[k] == 0x66 && code[k + 1] == 0xC7 && code[k + 2] is >= 0x80 and <= 0x87 and not 0x84 && code[k + 7] == 1 && code[k + 8] == 0
                && BitConverter.ToInt32(code.Slice(k + 3, 4)) is > 0x28 and < 0x2000 and var at)
                return at;
        return 0;
    }
}
