using System;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Vfx.Bridges
{
    /// <summary>
    ///     Adapts the first-party world tile stream to the VFX anchor event seam. ContentReady maps to
    ///     <see cref="IAmbientVfxAnchorEvents.ContentReady" /> and BeforeTileReset (the unload path) maps to
    ///     TileUnloading. It only translates coordinates; it never advances or mutates a tile.
    /// </summary>
    public sealed class WorldTileAnchorEventSource : IAmbientVfxAnchorEvents, IDisposable
    {
        private WorldTileStreamSource _stream;
        private IWorldTileGameplayEvents _gameplay;
        private Action<WorldTileInfo> _appliedHandler;
        private Action<WorldTileInfo> _resetHandler;

        public event Action<AmbientVfxTileKey> ContentReady;

        public event Action<AmbientVfxTileKey> TileUnloading;

        public WorldTileStreamSource Stream => _stream;

        public bool IsBound => _stream != null;

        /// <summary>Binds (or rebinds) a stream. False means the stream is null or cannot emit gameplay events.</summary>
        public bool Bind(WorldTileStreamSource stream)
        {
            if (stream == null) return false;
            if (_stream == stream) return true;

            Unbind();
            _stream = stream;
            _gameplay = WorldTileStreamSourceUtility.AsGameplayEvents(stream);
            if (_gameplay == null)
            {
                _stream = null;
                return false;
            }

            _appliedHandler = HandleApplied;
            _resetHandler = HandleReset;
            _gameplay.TileAppliedForGameplay += _appliedHandler;
            stream.BeforeTileReset += _resetHandler;
            return true;
        }

        public void Unbind()
        {
            if (_gameplay != null && _appliedHandler != null)
                _gameplay.TileAppliedForGameplay -= _appliedHandler;
            if (_stream != null && _resetHandler != null)
                _stream.BeforeTileReset -= _resetHandler;

            _stream = null;
            _gameplay = null;
            _appliedHandler = null;
            _resetHandler = null;
        }

        public void Dispose() => Unbind();

        /// <summary>Replays a tile that reached ContentReady before this source bound (loaded-world catch-up).</summary>
        internal void PublishContentReady(WorldTileInfo tile) => HandleApplied(tile);

        private void HandleApplied(WorldTileInfo tile)
        {
            if (tile.State < WorldTileState.ContentReady) return;
            ContentReady?.Invoke(KeyOf(tile));
        }

        private void HandleReset(WorldTileInfo tile) => TileUnloading?.Invoke(KeyOf(tile));

        private static AmbientVfxTileKey KeyOf(WorldTileInfo tile) =>
            new AmbientVfxTileKey(tile.Coord.X, tile.Coord.Z);
    }
}
