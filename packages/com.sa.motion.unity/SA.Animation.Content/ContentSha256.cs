using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
#if NET
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
#endif

namespace SA.Animation.Content
{
    internal static unsafe class ContentSha256
    {
        static readonly uint[] K =
        {
            0x428a2f98u, 0x71374491u, 0xb5c0fbcfu, 0xe9b5dba5u, 0x3956c25bu, 0x59f111f1u, 0x923f82a4u, 0xab1c5ed5u,
            0xd807aa98u, 0x12835b01u, 0x243185beu, 0x550c7dc3u, 0x72be5d74u, 0x80deb1feu, 0x9bdc06a7u, 0xc19bf174u,
            0xe49b69c1u, 0xefbe4786u, 0x0fc19dc6u, 0x240ca1ccu, 0x2de92c6fu, 0x4a7484aau, 0x5cb0a9dcu, 0x76f988dau,
            0x983e5152u, 0xa831c66du, 0xb00327c8u, 0xbf597fc7u, 0xc6e00bf3u, 0xd5a79147u, 0x06ca6351u, 0x14292967u,
            0x27b70a85u, 0x2e1b2138u, 0x4d2c6dfcu, 0x53380d13u, 0x650a7354u, 0x766a0abbu, 0x81c2c92eu, 0x92722c85u,
            0xa2bfe8a1u, 0xa81a664bu, 0xc24b8b70u, 0xc76c51a3u, 0xd192e819u, 0xd6990624u, 0xf40e3585u, 0x106aa070u,
            0x19a4c116u, 0x1e376c08u, 0x2748774cu, 0x34b0bcb5u, 0x391c0cb3u, 0x4ed8aa4au, 0x5b9cca4fu, 0x682e6ff3u,
            0x748f82eeu, 0x78a5636fu, 0x84c87814u, 0x8cc70208u, 0x90befffau, 0xa4506cebu, 0xbef9a3f7u, 0xc67178f2u
        };

        struct State
        {
            public fixed uint H[8];
            public fixed byte Block[64];
            public ulong TotalBytes;
            public int Buffered;
        }

        public struct Hasher
        {
            State _state;

            public static Hasher Create()
            {
                var hasher = default(Hasher);
                Init(ref hasher._state);
                return hasher;
            }

            public void Append(ReadOnlySpan<byte> data) => Update(ref _state, data);

            public void Finish(Span<byte> destination) => ContentSha256.Finish(ref _state, destination);
        }

        public static void Hash(ReadOnlySpan<byte> data, Span<byte> destination)
        {
            var state = default(State);
            Init(ref state);
            Update(ref state, data);
            Finish(ref state, destination);
        }

        public static void Hash3(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> c, Span<byte> destination)
        {
            var state = default(State);
            Init(ref state);
            Update(ref state, a);
            Update(ref state, b);
            Update(ref state, c);
            Finish(ref state, destination);
        }

        static void Init(ref State state)
        {
            state.H[0] = 0x6a09e667u;
            state.H[1] = 0xbb67ae85u;
            state.H[2] = 0x3c6ef372u;
            state.H[3] = 0xa54ff53au;
            state.H[4] = 0x510e527fu;
            state.H[5] = 0x9b05688cu;
            state.H[6] = 0x1f83d9abu;
            state.H[7] = 0x5be0cd19u;
            state.TotalBytes = 0;
            state.Buffered = 0;
        }

        static void Update(ref State state, ReadOnlySpan<byte> data)
        {
            if (data.Length == 0)
                return;
            state.TotalBytes += (ulong)data.Length;
            fixed (uint* statePtr = state.H)
            fixed (byte* buf = state.Block)
            fixed (byte* src = data)
            {
                var offset = 0;
                var len = data.Length;
                if (state.Buffered != 0)
                {
                    var space = 64 - state.Buffered;
                    if (len < space)
                    {
                        Buffer.MemoryCopy(src, buf + state.Buffered, space, len);
                        state.Buffered += len;
                        return;
                    }
                    Buffer.MemoryCopy(src, buf + state.Buffered, space, space);
                    Compress(statePtr, buf, 1);
                    state.Buffered = 0;
                    offset = space;
                    len -= space;
                }
                var fullBlocks = len >> 6;
                if (fullBlocks > 0)
                {
                    Compress(statePtr, src + offset, fullBlocks);
                    offset += fullBlocks << 6;
                    len -= fullBlocks << 6;
                }
                if (len > 0)
                {
                    Buffer.MemoryCopy(src + offset, buf, 64, len);
                    state.Buffered = len;
                }
            }
        }

        static void Finish(ref State state, Span<byte> destination)
        {
            if (destination.Length < 32)
                throw new ArgumentException("Destination too small.", nameof(destination));
            fixed (uint* statePtr = state.H)
            fixed (byte* buf = state.Block)
            {
                var buffered = state.Buffered;
                buf[buffered++] = 0x80;
                if (buffered > 56)
                {
                    for (var i = buffered; i < 64; i++)
                        buf[i] = 0;
                    Compress(statePtr, buf, 1);
                    buffered = 0;
                }
                for (var i = buffered; i < 56; i++)
                    buf[i] = 0;
                BinaryPrimitives.WriteUInt64BigEndian(new Span<byte>(buf + 56, 8), state.TotalBytes << 3);
                Compress(statePtr, buf, 1);
                for (var i = 0; i < 8; i++)
                    BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(i * 4, 4), statePtr[i]);
            }
        }

        static void Compress(uint* state, byte* data, int blocks)
        {
#if NET
            if (Sha256.IsSupported)
            {
                CompressArm(state, data, blocks);
                return;
            }
#endif
            CompressSoftware(state, data, blocks);
        }

#if NET
        static void CompressArm(uint* state, byte* data, int blocks)
        {
            var abcd = Vector128.Load(state);
            var efgh = Vector128.Load(state + 4);
            fixed (uint* kp = K)
            {
                for (var b = 0; b < blocks; b++)
                {
                    var block = (uint*)(data + (long)b * 64);
                    var abcd0 = abcd;
                    var efgh0 = efgh;
                    var w0 = AdvSimd.ReverseElement8(Vector128.Load(block));
                    var w1 = AdvSimd.ReverseElement8(Vector128.Load(block + 4));
                    var w2 = AdvSimd.ReverseElement8(Vector128.Load(block + 8));
                    var w3 = AdvSimd.ReverseElement8(Vector128.Load(block + 12));

                    Round4(ref abcd, ref efgh, w0 + Vector128.Load(kp));
                    w0 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w0, w1), w2, w3);
                    Round4(ref abcd, ref efgh, w1 + Vector128.Load(kp + 4));
                    w1 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w1, w2), w3, w0);
                    Round4(ref abcd, ref efgh, w2 + Vector128.Load(kp + 8));
                    w2 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w2, w3), w0, w1);
                    Round4(ref abcd, ref efgh, w3 + Vector128.Load(kp + 12));
                    w3 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w3, w0), w1, w2);

                    Round4(ref abcd, ref efgh, w0 + Vector128.Load(kp + 16));
                    w0 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w0, w1), w2, w3);
                    Round4(ref abcd, ref efgh, w1 + Vector128.Load(kp + 20));
                    w1 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w1, w2), w3, w0);
                    Round4(ref abcd, ref efgh, w2 + Vector128.Load(kp + 24));
                    w2 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w2, w3), w0, w1);
                    Round4(ref abcd, ref efgh, w3 + Vector128.Load(kp + 28));
                    w3 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w3, w0), w1, w2);

                    Round4(ref abcd, ref efgh, w0 + Vector128.Load(kp + 32));
                    w0 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w0, w1), w2, w3);
                    Round4(ref abcd, ref efgh, w1 + Vector128.Load(kp + 36));
                    w1 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w1, w2), w3, w0);
                    Round4(ref abcd, ref efgh, w2 + Vector128.Load(kp + 40));
                    w2 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w2, w3), w0, w1);
                    Round4(ref abcd, ref efgh, w3 + Vector128.Load(kp + 44));
                    w3 = Sha256.ScheduleUpdate1(Sha256.ScheduleUpdate0(w3, w0), w1, w2);

                    Round4(ref abcd, ref efgh, w0 + Vector128.Load(kp + 48));
                    Round4(ref abcd, ref efgh, w1 + Vector128.Load(kp + 52));
                    Round4(ref abcd, ref efgh, w2 + Vector128.Load(kp + 56));
                    Round4(ref abcd, ref efgh, w3 + Vector128.Load(kp + 60));

                    abcd += abcd0;
                    efgh += efgh0;
                }
            }
            abcd.Store(state);
            efgh.Store(state + 4);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Round4(ref Vector128<uint> abcd, ref Vector128<uint> efgh, Vector128<uint> wk)
        {
            var previous = abcd;
            abcd = Sha256.HashUpdate1(abcd, efgh, wk);
            efgh = Sha256.HashUpdate2(efgh, previous, wk);
        }
#endif

        static void CompressSoftware(uint* state, byte* data, int blocks)
        {
            var w = stackalloc uint[64];
            fixed (uint* kp = K)
            {
                for (var b = 0; b < blocks; b++)
                {
                    var p = data + (long)b * 64;
                    for (var i = 0; i < 16; i++)
                    {
                        var o = p + i * 4;
                        w[i] = ((uint)o[0] << 24) | ((uint)o[1] << 16) | ((uint)o[2] << 8) | o[3];
                    }
                    for (var i = 16; i < 64; i++)
                    {
                        var v15 = w[i - 15];
                        var v2 = w[i - 2];
                        var s0 = Ror(v15, 7) ^ Ror(v15, 18) ^ (v15 >> 3);
                        var s1 = Ror(v2, 17) ^ Ror(v2, 19) ^ (v2 >> 10);
                        w[i] = w[i - 16] + s0 + w[i - 7] + s1;
                    }
                    var a = state[0];
                    var bb = state[1];
                    var c = state[2];
                    var d = state[3];
                    var e = state[4];
                    var f = state[5];
                    var g = state[6];
                    var h = state[7];
                    for (var i = 0; i < 64; i++)
                    {
                        var s1 = Ror(e, 6) ^ Ror(e, 11) ^ Ror(e, 25);
                        var ch = (e & f) ^ (~e & g);
                        var t1 = h + s1 + ch + kp[i] + w[i];
                        var s0 = Ror(a, 2) ^ Ror(a, 13) ^ Ror(a, 22);
                        var maj = (a & bb) ^ (a & c) ^ (bb & c);
                        var t2 = s0 + maj;
                        h = g;
                        g = f;
                        f = e;
                        e = d + t1;
                        d = c;
                        c = bb;
                        bb = a;
                        a = t1 + t2;
                    }
                    state[0] += a;
                    state[1] += bb;
                    state[2] += c;
                    state[3] += d;
                    state[4] += e;
                    state[5] += f;
                    state[6] += g;
                    state[7] += h;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint Ror(uint value, int bits) => (value >> bits) | (value << (32 - bits));
    }
}
