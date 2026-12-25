using Toc.Core.Unreal;

namespace Toc.Core.Game;

/// <summary>Une mission lançable : son titre, puis le lieu. <paramref name="Dlc"/> vaut 0 ou 1 pour le jeu de base.</summary>
public sealed record MissionInfo(string Id, string Url, string Name, string Nickname, string Mode, string Campaign, int Dlc, bool Owned);

/// <summary>Lance une mission en solo depuis n'importe où : menu principal, poste de police ou autre mission.</summary>
public sealed class MissionLauncher
{
    // Lieux du jeu de base, utilisés tant que le jeu n'a pas encore donné ses propres noms.
    static readonly (string Id, string Place, string Title)[] Base =
    [
        ("Gas", "4U Gas Station", "Thank You, Come Again"),
        ("Streamer", "San Uriel Condominiums", "23 Megabytes A Second"),
        ("Meth", "213 Park Homes", "Twisted Nerve"),
        ("Agency", "Brixley Talent Time", "The Spider"),
        ("Ridgeline", "Ridgeline Trail", "A Lethal Obsession"),
        ("Penthouse", "Brisa Cove", "Ides of March"),
        ("Datacenter", "Mindjot Data Center", "Sinuous Trail"),
        ("Beachfront", "Kawayu Beach", "Ends of the Earth"),
        ("Importer", "Los Suenos Postal Service", "Greased Palms"),
        ("Valley", "Voll Health House", "Valley of the Dolls"),
        ("Campus", "Watt Community College", "Elephant"),
        ("Coyote", "Costa Vino Border Reserve", "Rust Belt"),
        ("Sins", "Clemente Hotel", "Sins of the Father"),
        ("Club", "Neon Nightclub", "Neon Tomb"),
        ("Dealer", "Caesar's Cars Dealership", "Buy Cheap, Buy Twice"),
        ("Farm", "Cherryessa Farm", "Carriers of the Vine"),
        ("Hospital", "Coastal Grove Medical Center", "Relapse"),
        ("Port", "Port Hokan", "Hide and Seek"),
    ];

    /// <summary>Liste minimale, affichée avant la première connexion au jeu.</summary>
    public static IReadOnlyList<MissionInfo> Defaults { get; } =
        [.. Base.Select(b => new MissionInfo(b.Id, Url(b.Id), b.Title, b.Place, N("Suspects barricadés"), "Los Sueños", 1, true))];

    static string Url(string id, string mode = "BarricadedSuspects") => $"RoN_{id}_{mode}_Core";

    /// <summary>« RoN_Gas_BarricadedSuspects_Core » devient « Gas ».</summary>
    public static string IdOf(string map)
    {
        string s = map;
        if (s.StartsWith("RoN_", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        foreach (string end in new[] { "_Core", "_BarricadedSuspects", "_ActiveShooter", "_BombThreat", "_HostageRescue", "_Raid" })
            if (s.EndsWith(end, StringComparison.OrdinalIgnoreCase)) s = s[..^end.Length];
        return s;
    }

    /// <summary>Nom lisible d'un niveau quand le jeu n'en donne pas.</summary>
    public static string Fallback(string map)
    {
        string id = IdOf(map);
        foreach (var b in Base)
            if (b.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) return b.Title;
        return id.Replace('_', ' ');
    }

    // ---- lecture dans le jeu -----------------------------------------------

    /// <summary>Lit les campagnes, les noms et les extensions possédées. Le jeu peut ralentir une seconde.</summary>
    public static List<MissionInfo> Read(GameContext g)
    {
        var res = new List<MissionInfo>();
        var settings = g.Default("CampaignSettings");
        nint list = settings.AddressOf("Campaigns", out var prop);
        if (list == 0 || prop is null) return res;
        var arr = g.Ue.Mem.Read<TArrayHeader>(list);
        int stride = g.Ue.ArrayElementSize(prop);
        if (arr.Num is <= 0 or > 64 || stride is < 0x18 or > 0x40) return res;

        var owned = OwnedDlc(g);
        var system = g.Default("KismetSystemLibrary");
        for (int i = 0; i < arr.Num; i++)
        {
            var soft = g.Ue.Mem.ReadBytes(arr.Data + i * stride, stride);
            if (soft is null) continue;
            var campaign = g.O(g.Do(system, "LoadAsset_Blocking", k => k.SetRaw("Asset", soft))?.Result<nint>() ?? 0);
            if (campaign.IsNull || !campaign.IsA("CampaignData")) continue;
            string title = campaign.Str("CampaignTitle");
            int dlc = campaign.Get<byte>("VersionRestriction");
            bool mine = dlc <= 1 || owned.Contains(dlc);
            foreach (string level in Strings(g, campaign, "Levels").Concat(Strings(g, campaign, "ExtraLevels")))
                res.AddRange(Level(g, level, title, dlc, mine).Where(m => res.All(o => !o.Url.Equals(m.Url, StringComparison.OrdinalIgnoreCase))));
        }
        return res;
    }

    static List<MissionInfo> Level(GameContext g, string level, string campaign, int dlc, bool owned)
    {
        string id = IdOf(level);
        string title = "", place = "";
        var call = g.Do(g.Default("BpGameplayHelperLib"), "GetMapDetailsFromName", k => k.Set("MapName", level));
        if (call is { Ok: true } && call.Function.Return is { } ret && g.Ue.FindStruct("LevelDataLookupTable") is { } row)
        {
            string Text(string field) => row.FindProp(field) is { } p ? g.Text(call.Bytes(ret.Name, p.Offset, p.TotalSize)) : "";
            title = Text("FriendlyLevelName");
            place = Text("LevelNickname");
        }
        var known = Base.FirstOrDefault(b => b.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (known.Id is null && title.Length == 0) return []; // niveau sans fiche : pas une mission jouable
        title = known.Id is not null && (title.Length == 0 || title.Equals(known.Title, StringComparison.OrdinalIgnoreCase)) ? known.Title : Readable(title);
        if (place.Length == 0) place = known.Place ?? "";
        var res = new List<MissionInfo> { new(id, Url(id), title, place, N("Suspects barricadés"), campaign, dlc, owned) };
        if (id.Equals("FastFood", StringComparison.OrdinalIgnoreCase))
            res.Add(new(id, Url(id, "ActiveShooter"), title, place, N("Tireur actif"), campaign, dlc, owned));
        return res;
    }

    /// <summary>Le jeu écrit ses titres en capitales : « LEFT BEHIND » devient « Left Behind ».</summary>
    public static string Readable(string title)
    {
        if (title.Any(char.IsLower)) return title;
        var words = title.ToLowerInvariant().Split(' ');
        for (int i = 0; i < words.Length; i++)
            if (words[i].Length > 0 && (i == 0 || words[i] is not ("a" or "an" or "and" or "at" or "by" or "de" or "in" or "of" or "on" or "or" or "the" or "to")))
                words[i] = char.ToUpperInvariant(words[i][0]) + words[i][1..];
        return string.Join(' ', words);
    }

    static List<string> Strings(GameContext g, GameObject o, string path)
    {
        var res = new List<string>();
        nint at = o.AddressOf(path, out _);
        if (at == 0) return res;
        var arr = g.Ue.Mem.Read<TArrayHeader>(at);
        for (int i = 0; i < arr.Num && i < 200; i++)
        {
            string s = g.Ue.Mem.ReadFString(arr.Data + i * 16);
            if (s.Length > 0) res.Add(s);
        }
        return res;
    }

    static HashSet<int> OwnedDlc(GameContext g)
    {
        var res = new HashSet<int>();
        nint at = g.Engine.Ref("GameInstance").AddressOf("OwnedDLCMap", out var prop);
        if (at == 0 || prop is null || g.Ue.MapLayout(prop) is not { } map) return res;
        foreach (nint e in g.Ue.SetElements(at, map.Stride))
            if (map.Value.Type != "BoolProperty" || g.Ue.Mem.Read<byte>(e + map.Value.Offset) != 0) res.Add(g.Ue.Mem.Read<byte>(e));
        return res;
    }

    // ---- lancement ----------------------------------------------------------

    enum Step { Idle, ToStation, Travel, Arriving, Ready }

    Step _step;
    string _url = "", _name = "";
    bool _auto, _viaStation;
    long _since;
    int _from;

    public bool Busy => _step != Step.Idle;
    /// <summary>Étape en cours, pour l'affichage.</summary>
    public string Status => _step switch
    {
        Step.ToStation when _viaStation => T("Ouverture du poste de police…"),
        Step.ToStation or Step.Travel or Step.Arriving => T($"Chargement : {_name}…"),
        Step.Ready => T("Préparation de l'équipe…"),
        _ => "",
    };

    /// <param name="auto">Passer l'écran de préparation et démarrer tout de suite.</param>
    public void Start(MissionInfo m, bool auto)
    {
        (_url, _name, _auto, _viaStation) = (m.Url, m.Name, auto, false);
        Go(Step.ToStation);
    }

    public void Cancel() => _step = Step.Idle;

    void Go(Step s) => (_step, _since) = (s, Environment.TickCount64);

    public void Tick(GameContext g)
    {
        if (_step == Step.Idle || g.Scene == Scene.Loading) return;
        long waited = Environment.TickCount64 - _since;
        switch (_step)
        {
            case Step.ToStation:
                if (g.Scene == Scene.Menu)
                {
                    if (g.Generation == _from && waited < 20000) return; // demande déjà envoyée
                    _from = g.Generation;
                    _since = Environment.TickCount64;
                    _viaStation = true;
                    g.Do(g.Mode, "GoToLobby", k => k.Set("bOnlineMode", false).Set("bFriendsOnly", false).Set("bMissionBuilder", false));
                    return;
                }
                if (!g.IsHost) { Fail(g, T("Seul l'hôte peut lancer une mission.")); return; }
                if (!g.HasPlayer && waited < 20000) return;
                Go(Step.Travel);
                break;
            case Step.Travel:
                _from = g.Generation;
                g.Do(g.Default("ReadyOrNotFunctionLibrary"), "ServerTravel", k => k.Set("URL", _url));
                Go(Step.Arriving);
                break;
            case Step.Arriving:
                if (g.Generation != _from && g.Scene == Scene.Mission)
                {
                    g.Log(T($"Mission chargée : {_name}"));
                    if (_auto) Go(Step.Ready); else _step = Step.Idle;
                }
                else if (waited > 90000) Fail(g, T("La mission n'a pas démarré."));
                break;
            case Step.Ready:
                if (g.Playing) _step = Step.Idle;
                else if (g.Planning && g.State.GetBool("bHasHostFinishedLoading"))
                {
                    // comme le bouton « Prêt » : quand tout le monde l'est, le jeu lance un décompte de 10 s, ramené ici à une seconde
                    g.Controller.Ref("PlayerState").SetBool("bReady", true);
                    if (g.State.Get<float>("TimeTillGameStartCountdown") is > 1 and <= 10) g.State.Set("TimeTillGameStartCountdown", 1f);
                }
                else if (waited > 60000) _step = Step.Idle;
                break;
        }
    }

    void Fail(GameContext g, string why)
    {
        _step = Step.Idle;
        g.Log(why);
    }

    /// <summary>Recommence la mission en cours en gardant son mode (partie rapide ou Commandant).</summary>
    public static string Reload(GameContext g) =>
        g.Do(g.Mode, "RestartGame")?.Ok == true ? T("La mission recommence") : T("Impossible de recommencer pour l'instant");
}
