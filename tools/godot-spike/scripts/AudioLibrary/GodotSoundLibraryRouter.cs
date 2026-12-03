// GodotSoundLibraryRouter.cs — G47/L18 pooled spatial/ambient audio router over the 10,275+
// semantic catalog: runtime .wav/.ogg/.mp3 loader with LRU cache & loop support, bounded 16-clip
// core-bank pre-warmer, anti-repeat bank picker, strict 12-voice pool, and zero-CPU Dummy guard.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public struct SoundLibraryTestResult
    {
        public bool Ok;
        public int TotalClips, CuratedBanks, UniversalClips, BankCount;
        public bool WavLoadOk, CacheReload, RoundRobinOk, CuratedResolved;
        public int PrewarmedClips, PrewarmedBanks;
        public long PrewarmMs;
        public bool PrewarmOk;
        public bool DummyDriverSafe;
        public int FootstepSurfaces;
        public int SpatialPoolCap;
        public bool AcousticsOk;

        public string FormatSmokeLine() =>
            $"[AudioLibrary] SelfTest={(Ok ? "PASS" : "FAIL")} TotalClips={TotalClips} " +
            $"CuratedBanks={CuratedBanks} UniversalClips={UniversalClips} WavLoadOk={WavLoadOk} " +
            $"PrewarmedClips={PrewarmedClips} PrewarmedBanks={PrewarmedBanks} PrewarmMs={PrewarmMs} " +
            $"DummyDriverSafe={DummyDriverSafe} FootstepSurfaces={FootstepSurfaces} " +
            $"SpatialPoolCap={SpatialPoolCap} AcousticsOk={AcousticsOk}";
    }

    public sealed partial class GodotSoundLibraryRouter
    {
        public const int PoolSize = GodotSpatialVoicePool.MaxVoices; // Strictly <= 12
        private const int AmbientChannels = 4;
        private const int LruMax = 96;
        private const float MaxDistanceM = 45f;
        private const int SelfTestRate = 22050;

        private struct PickHistory
        {
            public int Last0;
            public int Last1;
        }

        private Node3D _root;
        private readonly AudioStreamPlayer3D[] _pool = new AudioStreamPlayer3D[PoolSize];
        private readonly AudioStreamPlayer[] _ambient = new AudioStreamPlayer[AmbientChannels];
        private int _poolCursor;
        private bool _isDummyDriver;
        private SoundCatalog _catalog;
        private int _prewarmedClips;
        private int _prewarmedBanks;
        private long _prewarmElapsedMs;
        private int _dummySuppressedPlays;

        private readonly Dictionary<string, PickHistory> _lastPick = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AudioStream> _clips = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _prewarmedFirstPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<string> _lru = new();
        private readonly Random _rng = new(20471);

        public SoundCatalog Catalog => _catalog;
        public int PrewarmedClips => _prewarmedClips;
        public int PrewarmedBanks => _prewarmedBanks;
        public long PrewarmElapsedMs => _prewarmElapsedMs;
        public int CachedClipCount => _clips.Count;
        public bool IsDummyDriver => _isDummyDriver;
        public int DummySuppressedPlays => _dummySuppressedPlays;

        public void Initialize(Node parent)
        {
            _isDummyDriver = GodotAudioDriverGuard.DetectDummyOrHeadless();
            _catalog = GodotSoundLibraryIndexer.BuildOrLoad(false);
            if (!_isDummyDriver) PrewarmCoreBanks();
            if (parent == null) return;

            _root = new Node3D { Name = "GodotSoundLibrary" };
            parent.AddChild(_root);
            var sfxBus = GodotAudioDriverGuard.ResolveSafeBus("SFX");
            var ambBus = GodotAudioDriverGuard.ResolveSafeBus("Ambience");

            for (var i = 0; i < PoolSize; i++)
            {
                var p = new AudioStreamPlayer3D
                {
                    Name = $"Sfx3D_{i}",
                    Bus = sfxBus,
                    MaxDistance = MaxDistanceM,
                    AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance,
                };
                _root.AddChild(p);
                _pool[i] = p;
            }
            for (var i = 0; i < AmbientChannels; i++)
            {
                var a = new AudioStreamPlayer { Name = $"Ambient_{i}", Bus = ambBus, VolumeDb = -26f };
                _root.AddChild(a);
                _ambient[i] = a;
            }
        }

        public bool HasBankClips(string bankKey)
        {
            var list = ResolveBank(bankKey, out _);
            return list != null && list.Count > 0;
        }

        public bool TryPickOneShotStream(string bankKey, out AudioStream stream, bool allowInDummy = false)
        {
            stream = PickStream(bankKey, skipLoops: true, loop: false, allowInDummy: allowInDummy);
            return stream != null;
        }

        public bool TryPickLoopStream(string bankKey, out AudioStream stream, bool allowInDummy = false)
        {
            stream = PickStream(bankKey, skipLoops: false, loop: true, allowInDummy: allowInDummy);
            return stream != null;
        }

        public void PlaySfx(string bankKey, Vector3 worldPos, float volumeDb = 0f, float pitchScale = 0f)
        {
            if (_isDummyDriver)
            {
                _dummySuppressedPlays++;
                return;
            }
            var stream = PickStream(bankKey, skipLoops: true, loop: false, allowInDummy: false);
            if (stream == null) return;

            var p = AcquirePoolPlayer();
            if (p == null) return;
            p.Stream = stream;
            if (p.IsInsideTree()) p.GlobalPosition = worldPos;
            else p.Position = worldPos;
            p.PitchScale = pitchScale > 0.01f
                ? Math.Clamp(pitchScale, 0.5f, 2.0f)
                : 0.93f + (float)_rng.NextDouble() * 0.14f;
            p.VolumeDb = volumeDb;
            p.Play();
        }

        public void SetAmbientWeatherLoop(WeatherPreset weather, bool indoors)
        {
            var ch = _ambient.Length > 0 ? _ambient[0] : null;
            if (ch == null || !GodotObject.IsInstanceValid(ch)) return;
            ch.VolumeDb = weather switch
            {
                WeatherPreset.Storm => indoors ? -26f : -18f,
                WeatherPreset.Overcast => indoors ? -29f : -22f,
                _ => indoors ? -38f : -28f
            };
            if (_isDummyDriver)
            {
                _dummySuppressedPlays++;
                return;
            }
            var bank = weather switch
            {
                WeatherPreset.Storm => indoors ? "Ambience.RainRoof" : "Ambience.RainHeavy",
                WeatherPreset.Overcast => indoors ? "Ambience.RainRoof" : "Ambience.RainLight",
                _ => "Ambience.Wind",
            };
            var stream = PickStream(bank, skipLoops: false, loop: true, allowInDummy: false);
            if (stream == null) return;
            ch.Stream = stream;
            ch.Play();
        }

        private AudioStreamPlayer3D AcquirePoolPlayer()
        {
            for (var i = 0; i < PoolSize; i++)
            {
                var idx = (_poolCursor + i) % PoolSize;
                var cand = _pool[idx];
                if (cand != null && GodotObject.IsInstanceValid(cand) && !cand.Playing)
                {
                    _poolCursor = (idx + 1) % PoolSize;
                    return cand;
                }
            }
            var victim = _pool[_poolCursor];
            _poolCursor = (_poolCursor + 1) % PoolSize;
            return victim != null && GodotObject.IsInstanceValid(victim) ? victim : null;
        }

        private AudioStream PickStream(string bank, bool skipLoops, bool loop, bool allowInDummy)
        {
            if (_isDummyDriver && !allowInDummy) return null;
            var list = ResolveBank(bank, out var resolvedKey);
            if (list == null || list.Count == 0) return null;
            if (!_lastPick.ContainsKey(resolvedKey) && TryTakePrewarmed(bank, resolvedKey, list, out var warm))
                return warm;
            var idx = NextIndex(resolvedKey, list, skipLoops);
            return LoadClip(list[idx], loop);
        }

        private void RecordPickHistory(string bank, int idx)
        {
            if (_lastPick.TryGetValue(bank, out var hist))
                _lastPick[bank] = new PickHistory { Last0 = idx, Last1 = hist.Last0 };
            else
                _lastPick[bank] = new PickHistory { Last0 = idx, Last1 = -1 };
        }

        // Anti-repeat: avoids repeating the last pick (count>=2) and last 2 picks (count>=3),
        // while preferring single-hit clips over _loop files for one-shot SFX.
        private int NextIndex(string bank, List<string> list, bool skipLoops)
        {
            var count = list.Count;
            if (count <= 1) return 0;
            var hasHist = _lastPick.TryGetValue(bank, out var hist);
            var last0 = hasHist ? hist.Last0 : -1;
            var last1 = hasHist ? hist.Last1 : -1;

            var chosen = -1;
            for (var tries = 0; tries < 16; tries++)
            {
                var cand = _rng.Next(count);
                if (cand == last0 || (count >= 3 && cand == last1)) continue;
                if (skipLoops && IsLoopFilename(list[cand])) continue;
                chosen = cand;
                break;
            }

            if (chosen < 0)
            {
                do { chosen = _rng.Next(count); } while (chosen == last0);
            }
            RecordPickHistory(bank, chosen);
            return chosen;
        }

        private static bool IsLoopFilename(string path) =>
            !string.IsNullOrEmpty(path) &&
            (path.IndexOf("_loop", StringComparison.OrdinalIgnoreCase) >= 0 ||
             path.IndexOf("x8_loop", StringComparison.OrdinalIgnoreCase) >= 0);

        private AudioStream LoadClip(string path, bool loop = false)
        {
            var cacheKey = loop ? "L|" + path : path;
            if (_clips.TryGetValue(cacheKey, out var cached))
            {
                _lru.Remove(cacheKey);
                _lru.AddLast(cacheKey);
                return cached;
            }
            var stream = LoadFromDisk(path, loop);
            if (stream == null) return null;
            _clips[cacheKey] = stream;
            if (!loop) _clips[path] = stream;
            _lru.AddLast(cacheKey);
            while (_lru.Count > LruMax)
            {
                var evict = _lru.First.Value;
                _lru.RemoveFirst();
                _clips.Remove(evict);
            }
            return stream;
        }

        public static AudioStream LoadFromDisk(string path, bool loop = false)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var bytes = File.ReadAllBytes(path);
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".ogg":
                        var ogg = AudioStreamOggVorbis.LoadFromBuffer(bytes);
                        if (ogg != null && loop) ogg.Loop = true;
                        return ogg;
                    case ".mp3":
                        return new AudioStreamMP3 { Data = bytes, Loop = loop };
                    case ".wav":
                        return ParseWav(bytes, loop);
                    default:
                        return null;
                }
            }
            catch { return null; }
        }

        // Minimal RIFF/WAVE parser -> AudioStreamWav (supports 8-bit, 16-bit, and 24-bit->16-bit PCM).
        public static AudioStreamWav ParseWav(byte[] b, bool loop = false)
        {
            if (b == null || b.Length < 44) return null;
            if (b[0] != 'R' || b[1] != 'I' || b[2] != 'F' || b[3] != 'F') return null;
            int audioFmt = 1, channels = 1, rate = SelfTestRate, bits = 16, pos = 12;
            byte[] data = null;
            while (pos + 8 <= b.Length)
            {
                var id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                var sz = BitConverter.ToInt32(b, pos + 4);
                var body = pos + 8;
                if (sz < 0 || body + sz > b.Length) sz = b.Length - body;
                if (id == "fmt " && sz >= 16)
                {
                    audioFmt = BitConverter.ToInt16(b, body);
                    channels = BitConverter.ToInt16(b, body + 2);
                    rate = BitConverter.ToInt32(b, body + 4);
                    bits = BitConverter.ToInt16(b, body + 14);
                }
                else if (id == "data" && sz > 0)
                {
                    data = new byte[sz];
                    Array.Copy(b, body, data, 0, sz);
                }
                pos = body + sz + (sz & 1);
            }
            if (data == null || audioFmt != 1) return null;
            if (bits == 24) { data = DownconvertPcm24To16(data); bits = 16; }

            var bytesPerSample = bits == 8 ? 1 : 2;
            var frameBytes = Math.Max(1, channels) * bytesPerSample;
            var sampleFrames = data.Length / frameBytes;
            return new AudioStreamWav
            {
                Format = bits == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = Math.Max(8000, rate),
                Stereo = channels >= 2,
                LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
                LoopBegin = 0,
                LoopEnd = loop ? sampleFrames : 0,
                Data = data,
            };
        }

        private static byte[] DownconvertPcm24To16(byte[] src)
        {
            var sampleCount = src.Length / 3;
            var dst = new byte[sampleCount * 2];
            for (var i = 0; i < sampleCount; i++)
            {
                dst[i * 2] = src[i * 3 + 1];
                dst[i * 2 + 1] = src[i * 3 + 2];
            }
            return dst;
        }

        public SoundLibraryTestResult RunHeadlessSelfTest()
        {
            var built = GodotSoundLibraryIndexer.BuildOrLoad(true);
            var warm = GodotSoundLibraryIndexer.BuildOrLoad(false);
            _catalog = warm;
            _clips.Clear();
            _lru.Clear();
            _prewarmedFirstPath.Clear();
            _lastPick.Clear();

            var prevDummy = _isDummyDriver;
            _isDummyDriver = true;
            var beforeDummySuppress = _dummySuppressedPlays;
            PlaySfx("Footstep.Asphalt", Vector3.Zero, -4f);
            var dummyNoDecodeOk = _clips.Count == 0 && _dummySuppressedPlays == beforeDummySuppress + 1;

            PrewarmCoreBanks(allowInDummyForSelfTest: true);
            var prewarmHitsOk = VerifyPrewarmCacheHits();
            var folders = GodotSoundLibraryIndexer.CuratedFolderCount();
            var spatialReport = GodotAudioBridge.RunHeadlessSelfTest(this);
            _isDummyDriver = prevDummy;

            var r = new SoundLibraryTestResult
            {
                TotalClips = warm.TotalClips,
                CuratedBanks = warm.CuratedBanks,
                UniversalClips = warm.UniversalClips,
                BankCount = warm.Banks.Count,
                CacheReload = warm.FromCache && warm.TotalClips == built.TotalClips,
                CuratedResolved = folders == 0 || warm.CuratedBanks >= folders,
                RoundRobinOk = CheckRoundRobin(warm),
                WavLoadOk = CheckWavLoad(warm),
                PrewarmedClips = _prewarmedClips,
                PrewarmedBanks = _prewarmedBanks,
                PrewarmMs = _prewarmElapsedMs,
                PrewarmOk = _prewarmedClips > 0 && _prewarmedClips <= DefaultPrewarmMaxClips &&
                            _prewarmElapsedMs <= DefaultPrewarmBudgetMs && prewarmHitsOk,
                DummyDriverSafe = dummyNoDecodeOk && spatialReport.DummyDriverSafe,
                FootstepSurfaces = spatialReport.FootstepSurfaces,
                SpatialPoolCap = Math.Min(PoolSize, spatialReport.SpatialPoolCap),
                AcousticsOk = spatialReport.AcousticsOk,
            };
            r.Ok = warm.TotalClips > 0 && r.BankCount >= 25 &&
                   r.CacheReload && r.CuratedResolved && r.RoundRobinOk && r.WavLoadOk && r.PrewarmOk &&
                   r.DummyDriverSafe && r.FootstepSurfaces == GodotFootstepAcoustics.SurfaceCount &&
                   r.SpatialPoolCap == GodotSpatialVoicePool.MaxVoices && r.AcousticsOk;
            return r;
        }

        private bool CheckRoundRobin(SoundCatalog cat)
        {
            foreach (var kv in cat.Banks)
            {
                if (kv.Value.Count < 2) continue;
                var last = -1;
                for (var i = 0; i < 50; i++)
                {
                    var idx = NextIndex("__rr__" + kv.Key, kv.Value, skipLoops: false);
                    if (idx == last) return false;
                    last = idx;
                }
                return true;
            }
            return false;
        }

        private static bool CheckWavLoad(SoundCatalog cat)
        {
            foreach (var kv in cat.Banks)
                foreach (var p in kv.Value)
                    if (p.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && File.Exists(p))
                        return ParseWav(File.ReadAllBytes(p)) != null;
            try
            {
                var path = Path.Combine(@"A:\ZomberaTemp\worldsim-cache", "audio-selftest-tone.wav");
                File.WriteAllBytes(path, SynthWavBytes());
                var s = ParseWav(File.ReadAllBytes(path));
                return s != null && s.Data != null && s.Data.Length > 0 && s.MixRate == SelfTestRate;
            }
            catch { return false; }
        }

        private static byte[] SynthWavBytes()
        {
            const int count = 1024;
            var data = new byte[count * 2];
            for (var i = 0; i < count; i++)
            {
                var v = (short)(Math.Sin(i * 0.2) * 8000);
                data[i * 2] = (byte)(v & 0xFF);
                data[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + data.Length);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            w.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(SelfTestRate); w.Write(SelfTestRate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            w.Write(data.Length); w.Write(data);
            return ms.ToArray();
        }

        public void Shutdown()
        {
            for (var i = 0; i < PoolSize; i++)
            {
                if (_pool[i] != null && GodotObject.IsInstanceValid(_pool[i]))
                {
                    if (_pool[i].Playing) _pool[i].Stop();
                    _pool[i].Stream = null;
                }
                _pool[i] = null;
            }
            for (var i = 0; i < AmbientChannels; i++)
            {
                if (_ambient[i] != null && GodotObject.IsInstanceValid(_ambient[i]))
                {
                    if (_ambient[i].Playing) _ambient[i].Stop();
                    _ambient[i].Stream = null;
                }
                _ambient[i] = null;
            }
            _clips.Clear();
            _lru.Clear();
            _prewarmedFirstPath.Clear();
            _lastPick.Clear();
            _prewarmedClips = 0;
            _prewarmedBanks = 0;
            _prewarmElapsedMs = 0;
            if (_root != null && GodotObject.IsInstanceValid(_root)) { _root.QueueFree(); _root = null; }
        }
    }
}
