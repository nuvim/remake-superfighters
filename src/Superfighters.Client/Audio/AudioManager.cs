using Raylib_cs;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;

namespace Superfighters.Client.Audio;

/// <summary>
/// Loads and plays all 74 Flash sound assets mapped in content/base/sounds/sounds.json
/// with pooled sound aliases for overlapping playback and slowmotion pitch scaling.
/// </summary>
public sealed class AudioManager : IDisposable
{
    private const int AliasesPerSound = 8;

    private static readonly Dictionary<string, string> SoundAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EXPLOSION"] = "BARREL_EXPLOSION",
        ["ROCKET_EXPLOSION"] = "ROCKET_EXPLOSION",
        ["CRATE_BREAK"] = "BUSTWOOD",
        ["WOOD_BREAK"] = "BUSTWOOD",
        ["GLASS_SHATTER"] = "BUSTGLASS",
        ["GLASS_BREAK"] = "BUSTGLASS",
        ["MOLOTOV_BREAK"] = "BUSTMOLOTOV",
        ["KICK_IMPACT"] = "KICK",
        ["FIST_IMPACT"] = "MELEE_HIT",
        ["PLAYER_BURNED"] = "FIREBURST",
        ["THROW"] = "MELEE_SWING"
    };

    private sealed class LoadedSoundBank
    {
        public Sound Master { get; init; }
        public Sound[] Aliases { get; init; } = Array.Empty<Sound>();
        public int NextIdx { get; set; }
    }

    private readonly GameContentRegistry _content;
    private readonly TelemetryLogger? _telemetry;
    private readonly Dictionary<string, LoadedSoundBank> _banksByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _rng = new();

    private bool _audioReady;
    private bool _muted;
    private float _masterVolume = 0.7f;
    private Music _menuMusic;
    private bool _hasMenuMusic;
    private Music _ambientMusic;
    private bool _hasAmbientMusic;
    private int _activeTrack; // 0 = none, 1 = menu, 2 = ambient
    private float _lastMusicVolume = -1f;
    private float _lastMusicPitch = -1f;
    private int _verifiedMusicCount;

    public bool AudioReady => _audioReady;
    public bool Muted { get => _muted; set => _muted = value; }
    public float MasterVolume { get => _masterVolume; set => _masterVolume = Math.Clamp(value, 0f, 1f); }
    public int LoadedUniqueSounds => _banksByPath.Count + _verifiedMusicCount;
    public int MissingSoundCount { get; private set; }

    public AudioManager(GameContentRegistry content, TelemetryLogger? telemetry = null)
    {
        _content = content;
        _telemetry = telemetry;
    }

    public void Initialize(bool headlessAudioFallback = false)
    {
        try
        {
            Raylib.InitAudioDevice();
            _audioReady = Raylib.IsAudioDeviceReady();
        }
        catch
        {
            _audioReady = false;
        }

        LoadAllMappedSounds(headlessAudioFallback);
        LoadMusicStreams();
    }

    private void LoadMusicStreams()
    {
        if (!_audioReady) return;
        TryLoadMusic(_content.SoundTable.MenuMusic, out _menuMusic, out _hasMenuMusic);
        TryLoadMusic(_content.SoundTable.AmbientMusic, out _ambientMusic, out _hasAmbientMusic);
    }

    private void TryLoadMusic(string? relPath, out Music music, out bool loaded)
    {
        music = default;
        loaded = false;
        if (string.IsNullOrWhiteSpace(relPath)) return;
        string? fullPath = _content.ResolveAssetPath(relPath);
        if (fullPath == null || !File.Exists(fullPath)) return;
        try
        {
            music = Raylib.LoadMusicStream(fullPath);
            music.Looping = true;
            loaded = music.FrameCount > 0;
        }
        catch
        {
            loaded = false;
        }
    }

    /// <summary>
    /// Loops Flash menu music (superfighters_theme) in menus and ambient_loop_1 in matches
    /// with slowmotion pitch modulation (AS3: Sounds.as:37-179).
    /// </summary>
    public void UpdateMusic(bool inMatch, double slowmo = 1.0)
    {
        if (!_audioReady) return;

        if (_muted || _masterVolume <= 0.0001f)
        {
            if (_activeTrack == 1 && _hasMenuMusic) Raylib.StopMusicStream(_menuMusic);
            if (_activeTrack == 2 && _hasAmbientMusic) Raylib.StopMusicStream(_ambientMusic);
            _activeTrack = 0;
            _lastMusicVolume = -1f;
            _lastMusicPitch = -1f;
            return;
        }

        int desired = inMatch ? 2 : 1;
        if (desired != _activeTrack)
        {
            if (_activeTrack == 1 && _hasMenuMusic) Raylib.StopMusicStream(_menuMusic);
            if (_activeTrack == 2 && _hasAmbientMusic) Raylib.StopMusicStream(_ambientMusic);
            _activeTrack = desired;
            _lastMusicVolume = -1f;
            _lastMusicPitch = -1f;
            if (desired == 1 && _hasMenuMusic) Raylib.PlayMusicStream(_menuMusic);
            else if (desired == 2 && _hasAmbientMusic) Raylib.PlayMusicStream(_ambientMusic);
        }

        if (_activeTrack == 1 && _hasMenuMusic)
        {
            float vol = Math.Clamp(0.45f * _masterVolume, 0f, 1f);
            if (MathF.Abs(vol - _lastMusicVolume) > 0.002f)
            {
                Raylib.SetMusicVolume(_menuMusic, vol);
                _lastMusicVolume = vol;
            }
            if (MathF.Abs(1.0f - _lastMusicPitch) > 0.002f)
            {
                Raylib.SetMusicPitch(_menuMusic, 1.0f);
                _lastMusicPitch = 1.0f;
            }
            Raylib.UpdateMusicStream(_menuMusic);
        }
        else if (_activeTrack == 2 && _hasAmbientMusic)
        {
            // AS3 Sounds.as:156-179 — Flash ducks ambient volume proportionally during slowmotion (no chipmunk/pitch warp)
            float slowDuck = slowmo < 0.99 ? (float)Math.Clamp(slowmo, 0.12, 1.0) : 1.0f;
            float vol = Math.Clamp(0.35f * _masterVolume * slowDuck, 0f, 1f);
            if (MathF.Abs(vol - _lastMusicVolume) > 0.002f)
            {
                Raylib.SetMusicVolume(_ambientMusic, vol);
                _lastMusicVolume = vol;
            }
            if (MathF.Abs(1.0f - _lastMusicPitch) > 0.002f)
            {
                Raylib.SetMusicPitch(_ambientMusic, 1.0f);
                _lastMusicPitch = 1.0f;
            }
            Raylib.UpdateMusicStream(_ambientMusic);
        }
    }

    private void LoadAllMappedSounds(bool headlessAudioFallback)
    {
        MissingSoundCount = 0;
        _verifiedMusicCount = 0;
        var allFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Verify music files on disk without decoding full-length MP3 tracks into uncompressed PCM Sound banks
        foreach (string? musicRel in new[] { _content.SoundTable.MenuMusic, _content.SoundTable.AmbientMusic })
        {
            if (string.IsNullOrWhiteSpace(musicRel)) continue;
            string? fullMusic = _content.ResolveAssetPath(musicRel);
            if (fullMusic == null || !File.Exists(fullMusic) || new FileInfo(fullMusic).Length == 0)
            {
                MissingSoundCount++;
                _telemetry?.Log(0, "client", "missing_sound", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["soundPath"] = musicRel, ["reason"] = "music_not_found" });
            }
            else
            {
                _verifiedMusicCount++;
            }
        }

        foreach (var group in _content.SoundTable.Groups)
        {
            foreach (var file in group.Files)
            {
                if (!string.IsNullOrWhiteSpace(file))
                    allFiles.Add(file);
            }
        }

        foreach (string relPath in allFiles)
        {
            string? fullPath = _content.ResolveAssetPath(relPath);
            if (fullPath == null || !File.Exists(fullPath))
            {
                MissingSoundCount++;
                _telemetry?.Log(0, "client", "missing_sound", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["soundPath"] = relPath, ["reason"] = "file_not_found" });
                continue;
            }

            if (!_audioReady)
            {
                // On headless CI without an audio device, still verify file readability (>0 bytes)
                if (headlessAudioFallback && new FileInfo(fullPath).Length > 0)
                {
                    _banksByPath[relPath] = new LoadedSoundBank();
                }
                continue;
            }

            try
            {
                Sound master = Raylib.LoadSound(fullPath);
                if (master.FrameCount == 0)
                {
                    MissingSoundCount++;
                    _telemetry?.Log(0, "client", "missing_sound", TelemetrySeverity.Error,
                        data: new Dictionary<string, object?> { ["soundPath"] = relPath, ["reason"] = "decode_failed" });
                    continue;
                }

                var aliases = new Sound[AliasesPerSound];
                for (int a = 0; a < AliasesPerSound; a++)
                    aliases[a] = Raylib.LoadSoundAlias(master);

                _banksByPath[relPath] = new LoadedSoundBank { Master = master, Aliases = aliases };
            }
            catch (Exception ex)
            {
                MissingSoundCount++;
                _telemetry?.Log(0, "client", "missing_sound", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["soundPath"] = relPath, ["error"] = ex.Message });
            }
        }
    }

    public void PlaySimEvents(IReadOnlyList<SimEvent> events, double slowmo)
    {
        if (!_audioReady || _muted) return;
        float pitch = (float)Math.Clamp(slowmo, 0.35, 1.0);

        for (int i = 0; i < events.Count; i++)
        {
            if (events[i].Kind == SimEventKind.Sound)
            {
                PlayGroup(events[i].Name, pitch);
            }
        }
    }

    public void PlayGroup(string groupKey, float pitch = 1.0f)
    {
        if (!_audioReady || _muted || _masterVolume <= 0.0001f || string.IsNullOrWhiteSpace(groupKey)) return;

        // Normalize common aliases from AS3 Sound emitters to exact content/base/sounds/sounds.json keys (zero-alloc)
        string key = SoundAliases.TryGetValue(groupKey, out var mapped) ? mapped : groupKey;

        if (!_content.SoundGroups.TryGetValue(key, out var group) &&
            !_content.SoundGroups.TryGetValue(groupKey, out group))
        {
            return;
        }

        if (group.Files.Count == 0) return;
        string chosen = group.Files[_rng.Next(group.Files.Count)];
        if (!_banksByPath.TryGetValue(chosen, out var bank) || bank.Aliases.Length == 0) return;

        // Prefer a free (non-playing) alias slot so rapid firefights don't cut off active sounds
        int chosenIdx = bank.NextIdx;
        for (int a = 0; a < bank.Aliases.Length; a++)
        {
            int idx = (bank.NextIdx + a) % bank.Aliases.Length;
            if (!Raylib.IsSoundPlaying(bank.Aliases[idx]))
            {
                chosenIdx = idx;
                break;
            }
        }
        Sound snd = bank.Aliases[chosenIdx];
        bank.NextIdx = (chosenIdx + 1) % bank.Aliases.Length;

        float vol = Math.Clamp((float)(group.Volume * _content.SoundTable.DefaultEffectVolume * _masterVolume), 0f, 1f);
        if (vol <= 0.0001f) return;
        Raylib.SetSoundVolume(snd, vol);
        Raylib.SetSoundPitch(snd, pitch);
        Raylib.PlaySound(snd);
    }

    public void Dispose()
    {
        if (_audioReady)
        {
            if (_hasMenuMusic)
            {
                Raylib.StopMusicStream(_menuMusic);
                Raylib.UnloadMusicStream(_menuMusic);
                _hasMenuMusic = false;
            }
            if (_hasAmbientMusic)
            {
                Raylib.StopMusicStream(_ambientMusic);
                Raylib.UnloadMusicStream(_ambientMusic);
                _hasAmbientMusic = false;
            }
            _activeTrack = 0;
            foreach (var bank in _banksByPath.Values)
            {
                foreach (var alias in bank.Aliases)
                    Raylib.UnloadSoundAlias(alias);
                if (bank.Master.FrameCount > 0)
                    Raylib.UnloadSound(bank.Master);
            }
            Raylib.CloseAudioDevice();
            _audioReady = false;
        }
        _banksByPath.Clear();
    }
}
