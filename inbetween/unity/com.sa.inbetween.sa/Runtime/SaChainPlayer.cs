using Unity.Entities;
using UnityEngine;

namespace SA.Inbetween.Clips
{
    public enum ChainPlayback
    {
        Whole,
        PieceByPiece,
    }

    [DisallowMultipleComponent]
    public sealed class SaChainPlayer : MonoBehaviour
    {
        [Tooltip("The chain a Chain Track bake wrote (<Timeline>_Chain.asset).")]
        public SaChainAsset Chain;

        [Tooltip("Whole: plays the chain's single .saclip. Piece By Piece: plays each block and in-between clip in turn; when one ends the next takes over (Next).")]
        public ChainPlayback Playback = ChainPlayback.Whole;

        public bool Loop = true;
        public bool PlayOnStart = true;
        [Tooltip("Name of the character this player drives: the object that has Shared Family Authoring. Leave empty when the scene has one SA character.")]
        public string Character = "";
        public string Status = "Waiting for the character...";

        World world;
        Entity entity;
        SaClipHandle clip;
        int piece = -1;
        float elapsed;
        bool wanted;
        SaChainAsset attachedChain;
        ChainPlayback attachedPlayback;
        SaClipAsset attachedAsset;
        int attachedCount;
        float attachedDuration;
        float attachedSpeed;
        bool attachedLoop;

        public int Piece => piece;

        public bool IsPlaying => clip.IsValid && world != null && world.IsCreated && SaClipRuntime.IsAttached(world.EntityManager, entity, clip);

        void OnEnable() => wanted = PlayOnStart;

        void OnDisable() => Stop();

        public void Play() => wanted = true;

        public void Stop()
        {
            Detach();
            world = null;
            wanted = false;
            Status = "Stopped";
        }

        void Detach()
        {
            if (clip.IsValid && world != null && world.IsCreated)
                SaClipRuntime.Detach(world.EntityManager, entity, clip);
            clip = default;
            attachedChain = null;
            attachedAsset = null;
            piece = -1;
        }

        bool SourceChanged()
        {
            if (Chain == null || Chain != attachedChain || Playback != attachedPlayback)
                return true;
            if (Playback == ChainPlayback.Whole)
                return Loop != attachedLoop || Chain.Whole == null || Chain.Whole != attachedAsset;
            if (Chain.Pieces == null || piece < 0 || piece >= Chain.Pieces.Count || Chain.Pieces.Count != attachedCount)
                return true;
            var current = Chain.Pieces[piece];
            return current.Clip == null || current.Clip != attachedAsset ||
                current.Duration != attachedDuration || current.Speed != attachedSpeed;
        }

        internal void Update() => Tick(Time.deltaTime);

        internal void Tick(float deltaTime)
        {
            if (clip.IsValid)
            {
                if (!IsPlaying)
                {
                    Stop();
                    Status = SaClipRuntime.PlaybackUnavailable;
                    return;
                }
                if (SourceChanged())
                {
                    Stop();
                    Play();
                }
                else
                {
                    Advance(deltaTime);
                    return;
                }
            }

            StartWhenReady();
        }

        void Advance(float deltaTime)
        {
            if (Playback != ChainPlayback.PieceByPiece) return;
            elapsed += deltaTime;
            if (elapsed < Chain.Pieces[piece].Duration) return;
            var next = Chain.Next(piece, Loop);
            Detach();
            if (next < 0)
            {
                Status = "Finished " + Chain.name;
                return;
            }

            Attach(next, elapsed - attachedDuration);
        }

        void StartWhenReady()
        {
            if (!wanted) return;
            if (Chain == null || (Playback == ChainPlayback.Whole ? Chain.Whole == null : Chain.Pieces == null || Chain.Pieces.Count == 0))
            {
                Status = "No chain assigned (bake a Chain Track, then drop its _Chain asset here)";
                return;
            }

            var active = World.DefaultGameObjectInjectionWorld;
            if (active == null || !active.IsCreated)
            {
                Status = "Waiting for the animation world...";
                return;
            }

            var manager = active.EntityManager;
            if (!SaCharacterPick.TryFind(manager, Character, out var found, out var waiting))
            {
                Status = waiting;
                return;
            }

            world = active;
            entity = found;
            wanted = false;
            Attach(0, 0f);
        }

        void Attach(int index, float carry)
        {
            var whole = Playback == ChainPlayback.Whole;
            var asset = whole ? Chain.Whole : Chain.Pieces[index].Clip;
            if (asset == null || asset.Bytes == null || asset.Bytes.Length == 0)
            {
                Status = "Piece " + index + " has no clip; bake the chain again";
                return;
            }

            if (!SaClipRuntime.TryAttach(world.EntityManager, entity, asset.Bytes, whole && Loop, index == 0, out clip, out var error))
            {
                Status = error;
                return;
            }

            if (!whole && Chain.Pieces[index].Speed > 0f) SaClipRuntime.SetSpeed(world.EntityManager, entity, clip, Chain.Pieces[index].Speed);
            attachedChain = Chain;
            attachedPlayback = Playback;
            attachedAsset = asset;
            attachedLoop = Loop;
            attachedCount = whole ? 0 : Chain.Pieces.Count;
            attachedDuration = whole ? 0f : Chain.Pieces[index].Duration;
            attachedSpeed = whole ? 1f : Chain.Pieces[index].Speed;
            piece = index;
            elapsed = whole ? 0f : Mathf.Max(0f, carry);
            Status = "Playing " + (whole ? Chain.name : Chain.Pieces[index].Name);
        }
    }
}
