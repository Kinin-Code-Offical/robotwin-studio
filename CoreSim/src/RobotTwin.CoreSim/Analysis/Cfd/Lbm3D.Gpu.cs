using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using RobotTwin.CoreSim.Compute;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    public sealed partial class Lbm3D
    {
        private Lbm3DGpu? _gpu;

        /// <summary>[per-gpu] Where the steps run: the GPU's name once <see cref="UseGpu"/> took one, else "CPU".</summary>
        public string Device => _gpu?.Name ?? "CPU";

        /// <summary>[per-gpu] Why the last <see cref="UseGpu"/> kept the CPU (empty when it took the GPU).</summary>
        public string GpuProblem { get; private set; } = string.Empty;

        /// <summary>
        /// [per-gpu] Runs the steps on <paramref name="device"/> from now on (docs/gelistirici/tasarim/per-gpu.md): the populations
        /// move there and stay; the force and the parts' forces come back after
        /// each <see cref="Step"/>, the fields (<see cref="Ux"/>, <see cref="Rho"/>, …) when they are read, and what the caller changes between steps (<see cref="Solid"/>, the walls, the nested box's air,
        /// <see cref="SetCell"/>, <see cref="Uncover"/>, <see cref="AddMomentum"/>, <see cref="Shift"/>) goes there before the next.
        /// The fields themselves change only through those calls: written into directly, they would not reach the GPU.
        /// The same arithmetic as the CPU's in single precision: a result agrees with the CPU's, not bit for bit. False (and the CPU
        /// keeps the steps) when the device cannot hold the box or compile the kernels. The caller keeps the device and disposes it
        /// after <see cref="LeaveGpu"/>.
        /// </summary>
        public bool UseGpu(IGpuDevice? device)
        {
            if (_gpu != null) return true;
            if (device == null) return false;
            Lbm3DGpu? gpu = null;
            try
            {
                gpu = new Lbm3DGpu(this, device);
                gpu.SetPopulations(_f);
                _gpu = gpu;
                Touch();
                GpuProblem = string.Empty;
                return true;
            }
            catch (GpuException ex)
            {
                gpu?.Dispose();
                GpuProblem = ex.Message;
                return false;
            }
        }

        /// <summary>[per-gpu] Back to the CPU: the populations come back from the GPU and its buffers are freed.</summary>
        public void LeaveGpu()
        {
            if (_gpu == null) return;
            try
            {
                _gpu.GetPopulations(_f);
                if (_stale) Bring();
                if (SumsForces) (_sumFx, _sumFy, _sumFz) = TakeForces();
            }
            finally
            {
                _gpu.Dispose();
                _gpu = null;
                _stale = false;
            }
        }

        private volatile bool _stale;   // [hava-hiz] the GPU's fields are newer than the arrays here
        private readonly object _bringing = new object();

        private void Bring()
        {
            lock (_bringing)
            {
                if (!_stale) return;
                _gpu!.GetFields(_rho, _ux, _uy, _uz);
                _stale = false;
            }
        }

        internal void FieldsAhead() => _stale = true;

        internal Lbm3DGpu? Gpu => _gpu;

        /// <summary>[hava-hiz] The steps on the GPU <paramref name="other"/>'s run on (they can then hand each other their air there), until the handle is disposed, before the other's.</summary>
        public IDisposable OnGpuOf(Lbm3D other) => new GpuHold(other._gpu != null && UseGpu(other._gpu.Device) ? this : null, null);

        /// <summary>
        /// [hava-hiz] Whoever lays the solid cells and their walls out says which cells it wrote (<see cref="Touch(int, int)"/>): the rest are
        /// not compared with what the GPU holds before each step. Off (the default), all of them are.
        /// </summary>
        public bool SaysWhatItTouches { get; set; }

        private bool[]? _touched;

        /// <summary>[hava-hiz] Cells <paramref name="first"/> … <paramref name="last"/> were written (<see cref="Solid"/>, the walls, the mask, the floor, the owners).</summary>
        public void Touch(int first, int last)
        {
            if (_touched is not { } t) return;
            for (int c = first / Lbm3DGpu.Chunk; c <= last / Lbm3DGpu.Chunk; c++) t[c] = true;
        }

        /// <summary>[hava-hiz] Every cell may have been written.</summary>
        public void Touch()
        {
            if (_gpu == null || !SaysWhatItTouches) return;
            _touched ??= new bool[(Solid.Length + Lbm3DGpu.Chunk - 1) / Lbm3DGpu.Chunk];
            Array.Fill(_touched, true);
        }

        internal bool[]? Touched => SaysWhatItTouches ? _touched : null;

        /// <summary>
        /// [per-gpu] One computation's way onto the GPU: the device the preference (null: the app's setting, Settings → Hesap)
        /// and the host allow, the steps there until the returned handle is disposed (the populations then come back and the
        /// device is freed). <paramref name="problem"/> says why the CPU kept the steps when a GPU was there or was asked for and
        /// none took them; empty on the GPU, and when the CPU was chosen or the host has none (a headless run).
        /// </summary>
        public IDisposable OnGpu(ComputeDevice? preference, out string problem)
        {
            problem = string.Empty;
            var want = preference ?? GpuCompute.Preference;
            var device = GpuCompute.Open(want);
            if (device == null)
            {
                if (want == ComputeDevice.Gpu) problem = GpuCompute.LastProblem;
                return new GpuHold(null, null);
            }

            if (!UseGpu(device))
            {
                problem = device.Name + ": " + GpuProblem;
                device.Dispose();
                return new GpuHold(null, null);
            }

            return new GpuHold(this, device);
        }

        private sealed class GpuHold : IDisposable
        {
            private Lbm3D? _lbm;
            private IGpuDevice? _device;

            public GpuHold(Lbm3D? lbm, IGpuDevice? device)
            {
                _lbm = lbm;
                _device = device;
            }

            public void Dispose()
            {
                try
                {
                    _lbm?.LeaveGpu();
                }
                finally
                {
                    _device?.Dispose();
                    _lbm = null;
                    _device = null;
                }
            }
        }

        internal int[]? WallBaseArray => _wallBase;

        internal float[] WallArray => _wall;

        internal void SetForces(double fx, double fy, double fz, double[]? pieces)
        {
            BodyFx = fx;
            BodyFy = fy;
            BodyFz = fz;
            if (pieces != null) PieceForce = pieces;
            if (SumsForces) AddForces();
        }
    }

    /// <summary>
    /// [per-gpu] <see cref="Lbm3D"/>'s step as compute kernels: one thread a cell, the scalar path's every rule in its order (the
    /// nested box's air, the world box's far field, the free-slip floor, the pressure faces of Zou and He, the velocity inlet, the
    /// far field, curved and moving walls, the regularised collision with the Smagorinsky eddy viscosity and the sponge). Each
    /// fluid cell beside a solid keeps the force of its 18 links and the part each belongs to; the forces are then summed block by
    /// block of those cells, piece by piece, in their order: the same input gives the same answer on the same GPU. Only what changed between
    /// steps crosses to the GPU, in blocks of cells.
    /// </summary>
    internal sealed class Lbm3DGpu : IDisposable
    {
        internal const int Chunk = 4096;

        private readonly Lbm3D _lbm;
        private readonly IGpuDevice _device;
        private readonly int _n, _chunks;
        private readonly IGpuKernel _step, _blocks, _pieces, _edit, _shift, _boost;
        private IGpuBuffer _src, _dst;
        private readonly IGpuBuffer _cells, _macro, _linkOf;
        private int _linkCells;   // how many cells have links
        private IGpuBuffer _wall, _links, _linkCell, _sums, _ops, _nestAir;
        private int[]? _nestCells, _nestAt;
        private float[] _nestUp = Array.Empty<float>();
        private readonly Cell[] _cellData;
        private readonly bool[] _dirty;
        private readonly List<Op> _pending = new List<Op>();

        // what the GPU holds now, to send only the blocks that changed
        private bool[]? _solidSent, _maskSent, _floorSent;
        private int[]? _wallBaseSent, _ownerSent;
        private float[]? _wdSent, _wvSent, _wallSent;
        private readonly bool[] _fieldsDirty;   // blocks of Rho/Ux/Uy/Uz the CPU changed (a cell uncovered, the box shifted)
        private readonly int[] _linkOfData;
        private bool _perZSent;

        public string Name => _device.Name;

        public IGpuDevice Device => _device;

        [StructLayout(LayoutKind.Sequential)]
        private struct Cell
        {
            public uint SolidMask;   // bit 0 solid, bit 1 the force on it counted, bit 2 a floor's
            public int WallBase;
            public int Owner;
            public float Wd;
            public float Wx, Wy, Wz;
            public int NestAt;   // the cell's place in the nested box's entering air; −1 off its faces
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Op
        {
            public int Cell;
            public int Kind;   // 0 the cell at equilibrium at (Rho; U); 1 momentum U added at its density; 2 the mean of its neighbours' populations (From: a bit a direction)
            public float Rho, Ux, Uy, Uz;
            public int From;
            public float Pad1;
        }

        public Lbm3DGpu(Lbm3D lbm, IGpuDevice device)
        {
            _lbm = lbm;
            _device = device;
            _n = lbm.Nx * lbm.Ny * lbm.Nz;
            _chunks = (_n + Chunk - 1) / Chunk;
            var made = new List<IDisposable>();
            try
            {
                T Keep<T>(T d) where T : IDisposable
                {
                    made.Add(d);
                    return d;
                }

                _step = Keep(device.CreateKernel(Common + StepSource, "Step"));
                _blocks = Keep(device.CreateKernel(Common + ReduceSource, "BlockSums"));
                _pieces = Keep(device.CreateKernel(Common + ReduceSource, "PieceSums"));
                _edit = Keep(device.CreateKernel(Common + EditSource, "Edit"));
                _shift = Keep(device.CreateKernel(Common + ShiftSource, "Shift"));
                _boost = Keep(device.CreateKernel(Common + BoostSource, "Boost"));
                _src = Keep(device.CreateBuffer(19 * _n, 4));
                _dst = Keep(device.CreateBuffer(19 * _n, 4));
                _cells = Keep(device.CreateBuffer(_n, Marshal.SizeOf<Cell>()));
                _macro = Keep(device.CreateBuffer(4 * _n, 4));
                _linkOf = Keep(device.CreateBuffer(_n, 4));
                _wall = Keep(device.CreateBuffer(19, 4));
                _links = Keep(device.CreateBuffer(18 * 64, 16));
                _linkCell = Keep(device.CreateBuffer(64, 4));
                _sums = Keep(device.CreateBuffer(3 * lbm.Nz, 4));
                _ops = Keep(device.CreateBuffer(64, Marshal.SizeOf<Op>()));
                _nestAir = Keep(device.CreateBuffer(1, 16));
            }
            catch
            {
                foreach (var d in made) d.Dispose();
                throw;
            }

            _cellData = new Cell[_n];
            _dirty = new bool[_chunks];
            _linkOfData = new int[_n];
            _fieldsDirty = new bool[_chunks];
            FieldsChanged();
        }

        /// <summary>The CPU changed cell <paramref name="i"/>'s density or velocity: it goes up before the next step.</summary>
        public void FieldChanged(int i) => _fieldsDirty[i / Chunk] = true;

        /// <summary>The CPU changed the fields everywhere (the box shifted).</summary>
        public void FieldsChanged()
        {
            for (int c = 0; c < _chunks; c++) _fieldsDirty[c] = true;
        }

        public void SetPopulations(float[] f) => _device.Upload<float>(_src, f);

        public void GetPopulations(float[] f)
        {
            Flush();
            _device.Download<float>(_src, f);
        }

        public void SetEquilibrium(int cell, double rho, double ux, double uy, double uz) =>
            _pending.Add(new Op { Cell = cell, Kind = 0, Rho = (float)rho, Ux = (float)ux, Uy = (float)uy, Uz = (float)uz });

        public void AddMomentum(int cell, double dux, double duy, double duz) =>
            _pending.Add(new Op { Cell = cell, Kind = 1, Ux = (float)dux, Uy = (float)duy, Uz = (float)duz });

        /// <summary>[hava-cerceve] The cell as the mean of its neighbours in the directions of <paramref name="from"/>'s bits (none of them refilled in the same batch).</summary>
        public void Refill(int cell, int from) => _pending.Add(new Op { Cell = cell, Kind = 2, From = from });

        /// <summary>[hava-cerceve] Lbm3D.Boost's change of the populations and of the fields here (the CPU changes its own the same way).</summary>
        public void Boost(double dux, double duy, double duz)
        {
            SyncMacro();
            Flush();
            var c = Constants();
            WriteFloat(c, 72, dux);
            WriteFloat(c, 76, duy);
            WriteFloat(c, 80, duz);
            Run(_boost, _n, c, _src, _macro);
        }

        /// <summary>Lbm3D.Shift's move of the populations (the CPU moves the box's other fields).</summary>
        public void Shift(int sx, int sy, int sz)
        {
            Flush();
            var c = Constants();
            WriteInt(c, 96, sx);
            WriteInt(c, 100, sy);
            WriteInt(c, 104, sz);
            Run(_shift, _n, c, _src, _dst);
            (_src, _dst) = (_dst, _src);
        }

        private IGpuKernel? _settle;

        /// <summary>[hava-testere] <see cref="Lbm3D.Settle"/>, here.</summary>
        private void Settle(byte[] c, double share)
        {
            _settle ??= _device.CreateKernel(Common + SettleSource, "Settle");
            WriteFloat(c, 92, share);
            Run(_settle, _n, c, _src, _macro, _cells);
        }

        /// <summary><paramref name="count"/> steps: what changed goes up, the steps run, the forces come back (the fields when they are read).</summary>
        public void Step(int count, CancellationToken cancel)
        {
            SyncCells();
            SyncMacro();
            Flush();
            _lbm.FieldsAhead();
            var c = Constants();
            double share = _lbm.SettleShare;
            for (int s = 0; s < count; s++)
            {
                if ((s & 7) == 0) cancel.ThrowIfCancellationRequested();
                Run(_step, _n, c, _src, _dst, _cells, _wall, _macro, _linkOf, _links, _nestAir);
                (_src, _dst) = (_dst, _src);
                if (share > 0) Settle(c, share);
            }

            Fetch(c);
        }

        /// <summary>Compares a field the cells are made of with what was sent, block by block, and marks the blocks that changed.</summary>
        private bool Mark<T>(T[]? now, ref T[]? sent, int per) where T : struct
        {
            if (now == null)
            {
                if (sent == null) return false;
                sent = null;
                for (int c = 0; c < _chunks; c++) _dirty[c] = true;
                return true;
            }

            if (sent == null || sent.Length != now.Length)
            {
                sent = (T[])now.Clone();
                for (int c = 0; c < _chunks; c++) _dirty[c] = true;
                return true;
            }

            bool any = false;
            var touched = _lbm.Touched;
            for (int c = 0; c < _chunks; c++)
            {
                if (touched != null && !touched[c]) continue;   // [hava-hiz]
                int at = c * Chunk * per, length = Math.Min(Chunk * per, now.Length - at);
                if (length <= 0) break;
                var a = new ReadOnlySpan<T>(now, at, length);
                var b = new Span<T>(sent, at, length);
                if (MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes((ReadOnlySpan<T>)b))) continue;
                a.CopyTo(b);
                _dirty[c] = true;
                any = true;
            }

            return any;
        }

        private void SyncCells()
        {
            var l = _lbm;
            bool solid = Mark(l.Solid, ref _solidSent, 1);
            Mark(l.ForceMask, ref _maskSent, 1);
            Mark(l.Floor, ref _floorSent, 1);
            var wallBase = l.WallBaseArray;
            if (!ReferenceEquals(wallBase, _wallBaseSent))
            {
                // the walls' layout is replaced whole (SetWallFractions, Shift), never changed in place
                _wallBaseSent = wallBase;
                for (int c = 0; c < _chunks; c++) _dirty[c] = true;
            }

            Mark(l.Owner, ref _ownerSent, 1);
            Mark(l.WallBaseArray == null ? l.WallDistance : null, ref _wdSent, 1);
            Mark(l.WallVelocity, ref _wvSent, 3);
            if (l.Touched is { } touched) Array.Clear(touched, 0, touched.Length);
            SyncNest();
            System.Threading.Tasks.Parallel.For(0, _chunks, c =>
            {
                if (!_dirty[c]) return;
                int end = Math.Min(_n, (c + 1) * Chunk);
                for (int i = c * Chunk; i < end; i++) _cellData[i] = Build(i);
            });

            for (int c = 0; c < _chunks;)
            {
                if (!_dirty[c])
                {
                    c++;
                    continue;
                }

                int first = c;
                while (c < _chunks && _dirty[c]) _dirty[c++] = false;
                int at = first * Chunk, length = Math.Min(_n, c * Chunk) - at;
                _device.Upload<Cell>(_cells, new ReadOnlySpan<Cell>(_cellData, at, length), at);
            }

            var wall = l.WallArray;
            if (!ReferenceEquals(wall, _wallSent))
            {
                _wallSent = wall;
                if (wall.Length > 0)
                {
                    if (_wall.Count < wall.Length)
                    {
                        _wall.Dispose();
                        _wall = _device.CreateBuffer(wall.Length, 4);
                    }

                    // NaN (a link without a known surface) as −1: a kernel's NaN test does not survive the compiler's optimisation
                    var copy = new float[wall.Length];
                    for (int k = 0; k < copy.Length; k++) copy[k] = float.IsNaN(wall[k]) ? -1f : wall[k];
                    _device.Upload<float>(_wall, copy);
                }
            }

            if (solid || l.PeriodicZ != _perZSent) Links();
        }

        /// <summary>[hava-ince] The air entering a nested box: its faces' cells only, in a buffer of their own (the whole box's cells went up for it twice a coarse step).</summary>
        private void SyncNest(bool send = true)
        {
            var l = _lbm;
            if ((l.Nest != null) != (_nestAt != null))
            {
                _nestAt = null;
                _nestCells = null;
                for (int c = 0; c < _chunks; c++) _dirty[c] = true;
                if (l.Nest == null) return;
                var faces = new List<int>();
                _nestAt = new int[_n];
                for (int i = 0; i < _n; i++)
                {
                    int x = i % l.Nx, y = i / l.Nx % l.Ny, z = i / (l.Nx * l.Ny);
                    bool face = x == 0 || y == 0 || z == 0 || x == l.Nx - 1 || y == l.Ny - 1 || z == l.Nz - 1;
                    _nestAt[i] = face ? faces.Count : -1;
                    if (face) faces.Add(i);
                }

                _nestCells = faces.ToArray();
                _nestUp = new float[4 * _nestCells.Length];
                _nestAir.Dispose();
                _nestAir = _device.CreateBuffer(_nestCells.Length, 16);
                _nestCell?.Dispose();
                _nestCell = _device.CreateBuffer(_nestCells.Length, 4);
                _device.Upload<int>(_nestCell, _nestCells);
            }

            if (l.Nest is not { } nest) return;
            if (_entered)
            {
                _entered = false;   // [hava-hiz] the coarse box's air came in here
                return;
            }

            if (!send) return;
            for (int k = 0; k < _nestCells!.Length; k++) Array.Copy(nest, 4 * _nestCells[k], _nestUp, 4 * k, 4);
            _device.Upload<System.Numerics.Vector4>(_nestAir, MemoryMarshal.Cast<float, System.Numerics.Vector4>(_nestUp));
        }

        private Cell Build(int i)
        {
            var cell = new Cell
            {
                SolidMask = (_solidSent![i] ? 1u : 0u) | (_maskSent == null || _maskSent[i] ? 2u : 0u) | (_floorSent != null && _floorSent[i] ? 4u : 0u),
                WallBase = _wallBaseSent != null ? _wallBaseSent[i] : -1,
                Owner = _ownerSent != null ? _ownerSent[i] : -1,
                Wd = _wdSent != null ? _wdSent[i] : 0,
                NestAt = _nestAt != null ? _nestAt[i] : -1
            };
            if (_wvSent != null)
            {
                cell.Wx = _wvSent[3 * i];
                cell.Wy = _wvSent[3 * i + 1];
                cell.Wz = _wvSent[3 * i + 2];
            }

            return cell;
        }

        /// <summary>
        /// The fluid cells a link may join to a solid one (every fluid cell within one cell of a solid, across a periodic z),
        /// in the cells' order, the one their forces are summed in.
        /// </summary>
        private void Links()
        {
            var l = _lbm;
            var solid = _solidSent!;
            int nx = l.Nx, ny = l.Ny, nz = l.Nz;
            bool perZ = l.PeriodicZ;
            _perZSent = perZ;
            // [hava-hiz] slice by slice, each from the solid cells of its own and the two beside it
            int slice = nx * ny;
            var found = new List<int>[nz];
            System.Threading.Tasks.Parallel.For(0, nz, z =>
            {
                var near = new bool[slice];
                for (int dz = -1; dz <= 1; dz++)
                {
                    int from = z + dz;
                    if (perZ) from = (from + nz) % nz;
                    else if (from < 0 || from >= nz) continue;
                    var row = new ReadOnlySpan<bool>(solid, from * slice, slice);
                    for (int at = 0; at < slice; at++)
                    {
                        int next = row.Slice(at).IndexOf(true);
                        if (next < 0) break;
                        at += next;
                        int x = at % nx, y = at / nx;
                        for (int ay = Math.Max(0, y - 1); ay <= Math.Min(ny - 1, y + 1); ay++)
                        for (int ax = Math.Max(0, x - 1); ax <= Math.Min(nx - 1, x + 1); ax++)
                            near[ay * nx + ax] = true;
                    }
                }

                var mine = new List<int>();
                for (int k = 0, i = z * slice; k < slice; k++, i++)
                    if (near[k] && !solid[i]) mine.Add(i);
                    else _linkOfData[i] = -1;
                found[z] = mine;
            });

            var cells = new List<int>();
            foreach (var mine in found)
                foreach (int i in mine)
                {
                    _linkOfData[i] = cells.Count;
                    cells.Add(i);
                }

            _linkCells = cells.Count;
            int count = Math.Max(1, cells.Count);
            if (_linkCell.Count < count)
            {
                int size = Math.Max(count, _linkCell.Count + _linkCell.Count / 2);
                _linkCell.Dispose();
                _links.Dispose();
                _linkCell = _device.CreateBuffer(size, 4);
                _links = _device.CreateBuffer(18 * size, 16);
            }

            _device.Upload<int>(_linkOf, _linkOfData);
            if (cells.Count > 0) _device.Upload<int>(_linkCell, cells.ToArray());
        }

        /// <summary>The fields the CPU changed since they came back (a cell uncovered, the box shifted), block by block.</summary>
        private void SyncMacro()
        {
            var l = _lbm;
            for (int c = 0; c < _chunks;)
            {
                if (!_fieldsDirty[c])
                {
                    c++;
                    continue;
                }

                int first = c;
                while (c < _chunks && _fieldsDirty[c]) _fieldsDirty[c++] = false;
                int from = first * Chunk, count = Math.Min(_n, c * Chunk) - from;
                _device.Upload<float>(_macro, new ReadOnlySpan<float>(l.Rho, from, count), from);
                _device.Upload<float>(_macro, new ReadOnlySpan<float>(l.Ux, from, count), _n + from);
                _device.Upload<float>(_macro, new ReadOnlySpan<float>(l.Uy, from, count), 2 * _n + from);
                _device.Upload<float>(_macro, new ReadOnlySpan<float>(l.Uz, from, count), 3 * _n + from);
            }
        }

        /// <summary>The queued edits, in order; a cell edited twice waits for the next batch (one batch's threads touch distinct cells).</summary>
        private void Flush()
        {
            int at = 0;
            while (at < _pending.Count)
            {
                var seen = new HashSet<int>();
                int end = at;
                bool refill = _pending[at].Kind == 2;   // [hava-cerceve] refills read their neighbours: none of those is edited in the same batch
                while (end < _pending.Count && (_pending[end].Kind == 2) == refill && seen.Add(_pending[end].Cell)) end++;
                int count = end - at;
                if (_ops.Count < count)
                {
                    _ops.Dispose();
                    _ops = _device.CreateBuffer(Math.Max(count, 2 * _ops.Count), Marshal.SizeOf<Op>());
                }

                _device.Upload<Op>(_ops, _pending.GetRange(at, count).ToArray());
                var c = Constants();
                WriteInt(c, 96, count);
                Run(_edit, count, c, _src, _ops);
                at = end;
            }

            _pending.Clear();
        }

        /// <summary>[hava-hiz] The air's fields, into the box's arrays.</summary>
        public void GetFields(float[] rho, float[] ux, float[] uy, float[] uz)
        {
            _device.Download<float>(_macro, rho, 0);
            _device.Download<float>(_macro, ux, _n);
            _device.Download<float>(_macro, uy, 2 * _n);
            _device.Download<float>(_macro, uz, 3 * _n);
        }

        private IGpuBuffer? _last, _nestCell;
        private IGpuKernel? _keep, _enter;
        private bool _entered;

        /// <summary>[hava-hiz] Keeps the fields as they are, for what a nested box takes between this step and the next.</summary>
        public void KeepLast()
        {
            SyncMacro();
            _keep ??= _device.CreateKernel(Common + EnterSource, "Keep");
            _last ??= _device.CreateBuffer(4 * _n, 4);
            Run(_keep, _n, Constants(), _macro, _last);
        }

        /// <summary>
        /// [hava-hiz] The air entering this nested box from <paramref name="coarse"/>'s on the same GPU, <paramref name="t"/> of the way from its last
        /// step to this one: LbmNest.At in a kernel.
        /// </summary>
        public void Enter(Lbm3DGpu coarse, int x0, int y0, int z0, double t)
        {
            _entered = false;
            SyncNest(false);
            _enter ??= _device.CreateKernel(Common + EnterSource, "Enter");
            var c = Constants();
            WriteInt(c, 20, y0);
            WriteInt(c, 24, z0);
            WriteFloat(c, 32, t);
            WriteInt(c, 96, coarse._lbm.Nx);
            WriteInt(c, 100, coarse._lbm.Ny);
            WriteInt(c, 104, coarse._lbm.Nz);
            WriteInt(c, 108, x0);
            WriteInt(c, 36, _nestCells!.Length);
            Run(_enter, _nestCells.Length, c, coarse._macro, coarse._last!, coarse._cells, _nestCell!, _nestAir);
            _entered = true;
        }

        /// <summary>[iki-yonlu-kutu] <see cref="Lbm3D.Take"/>, here: the air of the box within, laid over the cells it covers.</summary>
        public void Take(Lbm3DGpu fine, int x0, int y0, int z0)
        {
            int cx = fine._lbm.Nx / 2, cy = fine._lbm.Ny / 2, cz = fine._lbm.Nz / 2;
            if (cx < 3 || cy < 3 || cz < 3) return;
            fine.SyncMacro();
            _take ??= _device.CreateKernel(Common + EnterSource, "Take");
            var c = Constants();
            WriteInt(c, 20, y0);
            WriteInt(c, 24, z0);
            WriteInt(c, 96, fine._lbm.Nx);
            WriteInt(c, 100, fine._lbm.Ny);
            WriteInt(c, 104, fine._lbm.Nz);
            WriteInt(c, 108, x0);
            Run(_take, (cx - 2) * (cy - 2) * (cz - 2), c, fine._macro, _macro, fine._cells, _cells, _src);
            _lbm.FieldsAhead();
        }

        private IGpuKernel? _take;
        private IGpuBuffer? _held, _at, _air;
        private IGpuKernel? _sample;
        private bool _holds;
        private (double X, double Y, double Z) _carried;

        /// <summary>[hava-hiz] The forces the steps left here since the last call (null: none).</summary>
        public (double X, double Y, double Z)? TakeForces()
        {
            if (!_holds) return null;
            _holds = false;
            var held = new float[_held!.Count];
            _device.Download<float>(_held, held);
            _device.Upload<float>(_held, new float[held.Length]);
            var (x, y, z) = _carried;
            _carried = (0, 0, 0);
            for (int b = 0; b + 2 < held.Length; b += 3) (x, y, z) = (x + held[b], y + held[b + 1], z + held[b + 2]);
            return (x, y, z);
        }

        /// <summary>[hava-hiz] The air's speed at <paramref name="count"/> places (4 floats each: x, y, z in cells) into <paramref name="speeds"/> (4 each), as AirGrid.AirAt reads it.</summary>
        public void Sample(float[] places, int count, float[] speeds)
        {
            if (count <= 0) return;
            _sample ??= _device.CreateKernel(Common + SampleSource, "Sample");
            if (_at == null || _at.Count < count)
            {
                _at?.Dispose();
                _air?.Dispose();
                _at = _device.CreateBuffer(count + count / 2, 16);
                _air = _device.CreateBuffer(count + count / 2, 16);
            }

            SyncMacro();
            _device.Upload<System.Numerics.Vector4>(_at, MemoryMarshal.Cast<float, System.Numerics.Vector4>(new ReadOnlySpan<float>(places, 0, 4 * count)));
            var c = Constants();
            WriteInt(c, 96, count);
            Run(_sample, count, c, _macro, _cells, _at, _air!);
            _device.Download<System.Numerics.Vector4>(_air!, MemoryMarshal.Cast<float, System.Numerics.Vector4>(new Span<float>(speeds, 0, 4 * count)));
        }

        /// <summary>The forces summed and back.</summary>
        private void Fetch(byte[] constants)
        {
            var l = _lbm;
            // [hava-hiz] the links' forces block by block, every block at once (a slice's, one thread each, was two thirds of the air's time)
            const int per = 32;
            int pieces = l.Owner != null ? Math.Max(0, l.Pieces) : 0;
            int blocks = (_linkCells + per - 1) / per;
            int perPiece = (int)Math.Max(per, (long)_linkCells * pieces / 32768), pieceBlocks = pieces > 0 ? (_linkCells + perPiece - 1) / perPiece : 0;
            int size = 3 * blocks + pieceBlocks * pieces * 6;
            if (l.SumsForces && pieces == 0)
            {
                // added to what the blocks held: nothing waits for the card until the forces are asked for
                if (_held == null || _held.Count < size)
                {
                    if (TakeForces() is { } had) _carried = (_carried.X + had.X, _carried.Y + had.Y, _carried.Z + had.Z);
                    _held?.Dispose();
                    _held = _device.CreateBuffer(Math.Max(64, size + size / 4), 4);
                    _device.Upload<float>(_held, new float[_held.Count]);
                }

                WriteInt(constants, 96, _linkCells);
                WriteInt(constants, 100, per);
                WriteInt(constants, 104, 1);
                Run(_blocks, blocks, constants, _links, _linkCell, _held);
                _holds = true;
                return;
            }

            if (_sums.Count < size)
            {
                _sums.Dispose();
                _sums = _device.CreateBuffer(size, 4);
            }

            WriteInt(constants, 96, _linkCells);
            WriteInt(constants, 100, per);
            WriteInt(constants, 104, 0);
            Run(_blocks, blocks, constants, _links, _linkCell, _sums);
            if (pieces > 0)
            {
                WriteInt(constants, 100, perPiece);
                WriteInt(constants, 104, 3 * blocks);
                Run(_pieces, pieceBlocks * pieces, constants, _links, _linkCell, _sums);
            }

            var sums = new float[size];
            _device.Download<float>(_sums, sums);
            double fx = 0, fy = 0, fz = 0;
            for (int b = 0; b < blocks; b++)
            {
                fx += sums[3 * b];
                fy += sums[3 * b + 1];
                fz += sums[3 * b + 2];
            }

            double[]? pf = null;
            if (pieces > 0)
            {
                pf = new double[pieces * 6];
                for (int b = 0; b < pieceBlocks; b++)
                    for (int k = 0; k < pieces * 6; k++)
                        pf[k] += sums[3 * blocks + b * pieces * 6 + k];
            }

            l.SetForces(fx, fy, fz, pf);
        }

        /// <summary>The kernels' constants (112 bytes): the box, its rules and its rates.</summary>
        private byte[] Constants()
        {
            var l = _lbm;
            var c = new byte[112];
            uint flags = 0;
            if (l.WorldBox) flags |= 1;
            if (l.FarField == LbmFarField.Open) flags |= 2;
            if (l.Regularized) flags |= 4;
            if (l.PeriodicZ) flags |= 8;
            if (l.FloorSlip && !l.PeriodicZ) flags |= 16;
            if (l.SpongeBottom) flags |= 32;
            if (l.WallBaseArray != null) flags |= 64;
            if (l.WallBaseArray == null && l.WallDistance != null) flags |= 128;
            if (l.WallVelocity != null) flags |= 256;
            if (l.Nest != null) flags |= 512;
            if (l.Floor != null) flags |= 1024;
            if (!double.IsNaN(l.InletDensity)) flags |= 2048;
            if (!double.IsNaN(l.OutletDensity)) flags |= 4096;
            if (!double.IsNaN(l.YMinDensity)) flags |= 8192;
            if (!double.IsNaN(l.YMaxDensity)) flags |= 16384;
            if (!double.IsNaN(l.ZMinDensity)) flags |= 32768;
            if (!double.IsNaN(l.ZMaxDensity)) flags |= 65536;
            int pieces = l.Owner != null ? Math.Max(0, l.Pieces) : 0;
            WriteInt(c, 0, l.Nx);
            WriteInt(c, 4, l.Ny);
            WriteInt(c, 8, l.Nz);
            WriteInt(c, 12, _n);
            BitConverter.GetBytes(flags).CopyTo(c, 16);
            WriteInt(c, 20, l.Sponge);
            WriteInt(c, 24, pieces);
            double tau0 = l.Tau, cs = l.Smagorinsky;
            WriteFloat(c, 32, tau0);
            WriteFloat(c, 36, cs);
            WriteFloat(c, 40, l.Ux0);
            WriteFloat(c, 44, Math.Max(tau0, 3 * l.SpongeViscosity + 0.5));
            WriteFloat(c, 48, Value(l.InletDensity));
            WriteFloat(c, 52, Value(l.OutletDensity));
            WriteFloat(c, 56, Value(l.YMinDensity));
            WriteFloat(c, 60, Value(l.YMaxDensity));
            WriteFloat(c, 64, Value(l.ZMinDensity));
            WriteFloat(c, 68, Value(l.ZMaxDensity));
            WriteFloat(c, 72, l.AmbientX);
            WriteFloat(c, 76, l.AmbientY);
            WriteFloat(c, 80, l.AmbientZ);
            WriteFloat(c, 84, 18 * Math.Sqrt(2) * cs * cs);
            return c;
        }

        private static double Value(double v) => double.IsNaN(v) ? 1 : v;

        private static void WriteInt(byte[] c, int at, int v) => BitConverter.GetBytes(v).CopyTo(c, at);

        private static void WriteFloat(byte[] c, int at, double v) => BitConverter.GetBytes((float)v).CopyTo(c, at);

        /// <summary>A kernel over <paramref name="threads"/> threads, 64 a group; past 65 535 groups the groups go in rows.</summary>
        private void Run(IGpuKernel kernel, int threads, byte[] constants, params IGpuBuffer[] buffers)
        {
            if (threads <= 0) return;
            int groups = (threads + 63) / 64;
            int gx = Math.Min(groups, 65535), gy = (groups + gx - 1) / gx;
            WriteInt(constants, 28, gx * 64);   // a row's threads
            _device.Dispatch(kernel, gx, gy, 1, constants, buffers);
        }

        public void Dispose()
        {
            foreach (var d in new IDisposable[] { _step, _blocks, _pieces, _edit, _shift, _boost, _src, _dst, _cells, _macro, _linkOf, _wall, _links, _linkCell, _sums, _ops, _nestAir })
                d.Dispose();
            foreach (var d in new IDisposable?[] { _last, _nestCell, _keep, _enter, _take, _settle, _held, _at, _air, _sample }) d?.Dispose();
        }

        // Constants: NX NY NZ N | Flags Sponge Pieces RowThreads | Tau0 Cs U0 TauSponge | RhoIn RhoOut RhoY0 RhoY1 |
        // RhoZ0 RhoZ1 Ax Ay | Az Smag – – | Extra0..3 (Edit: the count; Shift: the move)
        private const string Common = @"
cbuffer P : register(b0)
{
    uint NX, NY, NZ, N;
    uint Flags; int Sponge; uint Pieces; uint RowThreads;
    float Tau0, Cs, U0, TauSponge;
    float RhoIn, RhoOut, RhoY0, RhoY1;
    float RhoZ0, RhoZ1, Ax, Ay;
    float Az, Smag, Pad0, Pad1;
    int Extra0, Extra1, Extra2, Extra3;
};

static const int CX[19] = { 0, 1, -1, 0, 0, 0, 0, 1, -1, 1, -1, 1, -1, 1, -1, 0, 0, 0, 0 };
static const int CY[19] = { 0, 0, 0, 1, -1, 0, 0, 1, -1, -1, 1, 0, 0, 0, 0, 1, -1, 1, -1 };
static const int CZ[19] = { 0, 0, 0, 0, 0, 1, -1, 0, 0, 0, 0, 1, -1, -1, 1, 1, -1, -1, 1 };
static const float WQ[19] = { 1.0 / 3, 1.0 / 18, 1.0 / 18, 1.0 / 18, 1.0 / 18, 1.0 / 18, 1.0 / 18, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36, 1.0 / 36 };
static const int OPP[19] = { 0, 2, 1, 4, 3, 6, 5, 8, 7, 10, 9, 12, 11, 14, 13, 16, 15, 18, 17 };
static const int MZ[19] = { 0, 1, 2, 3, 4, 6, 5, 7, 8, 9, 10, 13, 14, 11, 12, 17, 18, 15, 16 };

float Eq(int q, float rho, float ux, float uy, float uz)
{
    float cu = CX[q] * ux + CY[q] * uy + CZ[q] * uz;
    float uu = ux * ux + uy * uy + uz * uz;
    return WQ[q] * rho * (1 + 3 * cu + 4.5 * cu * cu - 1.5 * uu);
}

uint CellOf(uint3 id) { return id.y * RowThreads + id.x; }
";

        private const string StepSource = @"
#define F_BOX 1u
#define F_OPEN 2u
#define F_REG 4u
#define F_PERZ 8u
#define F_SLIP 16u
#define F_SPONGEBOTTOM 32u
#define F_WALLBASE 64u
#define F_WD 128u
#define F_WV 256u
#define F_NEST 512u
#define F_FLOOR 1024u
#define F_ZIN 2048u
#define F_ZOUT 4096u
#define F_ZY0 8192u
#define F_ZY1 16384u
#define F_ZZ0 32768u
#define F_ZZ1 65536u

struct Cell { uint SolidMask; int WallBase; int Owner; float Wd; float Wx; float Wy; float Wz; int NestAt; };

int Axis(int axis, int q) { return axis == 0 ? CX[q] : axis == 1 ? CY[q] : CZ[q]; }

void ZouHe(inout float f[19], float rho, int axis, int side)
{
    float s0 = 0, sOut = 0;
    float nt[3] = { 0, 0, 0 };
    [unroll] for (int q = 0; q < 19; q++)
    {
        int cn = Axis(axis, q);
        if (cn == 0)
        {
            s0 += f[q];
            [unroll] for (int t = 0; t < 3; t++) if (t != axis) nt[t] += 0.5 * Axis(t, q) * f[q];
        }
        else if (cn == -side) sOut += f[q];
    }

    float m = rho * side * (1 - (s0 + 2 * sOut) / rho);
    [unroll] for (int q2 = 0; q2 < 19; q2++)
    {
        int cn2 = Axis(axis, q2);
        if (cn2 != side) continue;
        bool along = CX[q2] * CX[q2] + CY[q2] * CY[q2] + CZ[q2] * CZ[q2] == 1;
        float v = f[OPP[q2]] + cn2 * m / (along ? 3.0 : 6.0);
        [unroll] for (int t2 = 0; t2 < 3; t2++) if (t2 != axis) v -= Axis(t2, q2) * nt[t2];
        f[q2] = v;
    }
}

void ZouHeX(inout float f[19], float rho, int side)
{
    float s0 = f[0] + f[3] + f[4] + f[5] + f[6] + f[15] + f[16] + f[17] + f[18];
    float nxy = 0.5 * (f[3] - f[4] + f[15] - f[16] + f[17] - f[18]);
    float nxz = 0.5 * (f[5] - f[6] + f[15] - f[16] - f[17] + f[18]);
    if (side > 0)
    {
        float ux = 1 - (s0 + 2 * (f[2] + f[8] + f[10] + f[12] + f[14])) / rho, m = rho * ux;
        f[1] = f[2] + m / 3;
        f[7] = f[8] + m / 6 - nxy;
        f[9] = f[10] + m / 6 + nxy;
        f[11] = f[12] + m / 6 - nxz;
        f[13] = f[14] + m / 6 + nxz;
    }
    else
    {
        float ux = -1 + (s0 + 2 * (f[1] + f[7] + f[9] + f[11] + f[13])) / rho, m = rho * ux;
        f[2] = f[1] - m / 3;
        f[8] = f[7] - m / 6 + nxy;
        f[10] = f[9] - m / 6 - nxy;
        f[12] = f[11] - m / 6 + nxz;
        f[14] = f[13] - m / 6 - nxz;
    }
}

RWStructuredBuffer<float> Src : register(u0);
RWStructuredBuffer<float> Dst : register(u1);
RWStructuredBuffer<Cell> Cells : register(u2);
RWStructuredBuffer<float> Wall : register(u3);
RWStructuredBuffer<float> Macro : register(u4);
RWStructuredBuffer<int> LinkOf : register(u5);
RWStructuredBuffer<float4> Links : register(u6);
RWStructuredBuffer<float4> NestAir : register(u7);

// The population arriving at cell i along q: streamed from its neighbour, or what the boundary it comes through gives
// (zou gathers the pressure faces met: x−, x+, y−, y+, z−, z+). A link into a solid also leaves its force in Links. One
// value returned and written once by the caller: the compiler's loop lost writes to a local array made behind continue.
// What the floor under the cell takes from its air (Lbm3D.Floor, WallDrag), set before its links are pulled.
static float2 Taken;

// Whether one of the cell's links goes into a moving wall.
static bool ByMoving;

// Along one axis, for a cell at `at` and a population with speed c along it: which way the other air to read lies, and how much of it in sixths
int2 Aside(int at, int c, int count)
{
    bool low = at == 0, high = at == count - 1;
    if ((low && c > 0) || (high && c < 0)) return int2(0, 0);                    // it comes in through this face
    if (low || high) return int2(low ? 1 : -1, c == 0 ? 2 : 4);                  // the air here is half a cell out, the next one's one cell in
    if (c == 0) return int2(0, 0);
    int to = at - c;
    return int2(-c, to == 0 || to == count - 1 ? 2 : 3);                         // halfway to the next one's, whose air may be half a cell further out
}

float Share(int sixths, int other) { return other != 0 ? sixths / 6.0 : 1 - sixths / 6.0; }

float Pull(int q, uint i, int x, int y, int z, bool inner, Cell me, int wb, int link, float rhoI, float uxI, float uyI, float uzI, inout uint zou)
{
    int nx = (int)NX, ny = (int)NY, nz = (int)NZ;
    int j;
    if (inner) j = (int)i - (CX[q] + CY[q] * nx + CZ[q] * nx * ny);
    else
    {
        int sx = x - CX[q], sy = y - CY[q], sz = z - CZ[q];
        if ((Flags & F_PERZ) != 0) { if (sz < 0) sz += nz; else if (sz >= nz) sz -= nz; }
        bool outside = sx < 0 || sx >= nx || sy < 0 || sy >= ny || sz < 0 || sz >= nz;
        if ((Flags & F_NEST) != 0 && outside)
        {
            // half a cell back along the population's own way (Lbm3D.Entering)
            int2 ox = Aside(x, CX[q], nx), oy = Aside(y, CY[q], ny), oz = Aside(z, CZ[q], nz);
            float4 air = 0;
            [unroll] for (int k = 0; k < 8; k++)
            {
                int3 b = int3(k & 1, (k >> 1) & 1, k >> 2);
                float w = Share(ox.y, b.x) * Share(oy.y, b.y) * Share(oz.y, b.z);
                if (w > 0) air += w * NestAir[max(0, Cells[(uint)(((z + b.z * oz.x) * ny + y + b.y * oy.x) * nx + x + b.x * ox.x)].NestAt)];
            }
            return Eq(q, air.x, air.y, air.z, air.w);
        }
        if ((Flags & F_SLIP) != 0 && sz < 0)
        {
            // the free-slip ground, before a world box's far field: a box asked for a slip floor has it as its ground
            int rx = max(0, min(nx - 1, x - CX[q])), ry = max(0, min(ny - 1, y - CY[q]));
            int r = (z * ny + ry) * nx + rx;
            return (Cells[r].SolidMask & 1u) != 0 ? Src[OPP[q] * N + i] : Src[MZ[q] * N + r];
        }

        if ((Flags & F_BOX) != 0 && outside)
        {
            // the ambient air along its own direction; elsewhere ambient and edge air blended over ±10⁻³ of the inflow
            if (CX[q] * Ax + CY[q] * Ay + CZ[q] * Az > 0) return Eq(q, 1, Ax, Ay, Az);
            float inflow = (sx < 0 ? uxI : sx >= nx ? -uxI : 0) + (sy < 0 ? uyI : sy >= ny ? -uyI : 0) + (sz < 0 ? uzI : sz >= nz ? -uzI : 0);
            float wIn = saturate(0.5 + inflow * 500);
            return wIn * Eq(q, 1, Ax, Ay, Az) + (1 - wIn) * Eq(q, 1, uxI, uyI, uzI);
        }

        if (sx < 0 && (Flags & F_ZIN) != 0) { zou |= 1u; return 0; }
        if (sx >= nx && (Flags & F_ZOUT) != 0) { zou |= 2u; return 0; }
        if (sy < 0 && (Flags & F_ZY0) != 0) { zou |= 4u; return 0; }
        if (sy >= ny && (Flags & F_ZY1) != 0) { zou |= 8u; return 0; }
        if (sz < 0 && (Flags & F_ZZ0) != 0) { zou |= 16u; return 0; }
        if (sz >= nz && (Flags & F_ZZ1) != 0) { zou |= 32u; return 0; }
        if (sx < 0) return Src[OPP[q] * N + i] + 6 * WQ[q] * CX[q] * U0;   // the velocity inlet as a moving wall half a cell out (Ladd)
        if (sy < 0 || sy >= ny || sz < 0 || sz >= nz)
        {
            // open sides: what is drawn in comes from the stream, with its head less what the air farther out costs to move (Lbm3D.Outer)
            if ((Flags & F_OPEN) == 0) return Eq(q, 1, U0, 0, 0);
            float vy = sy < 0 || sy >= ny ? uyI : 0, vz = sz < 0 || sz >= nz ? uzI : 0;
            float inflow = (sy < 0 ? vy : -vy) + (sz < 0 ? vz : -vz), wIn = saturate(0.5 + inflow * 500);
            return wIn * Eq(q, 1 - 1.5 * (vy * vy + vz * vz) - 6 * U0 * inflow, U0, vy, vz) + (1 - wIn) * Eq(q, 1, uxI, uyI, uzI);
        }

        if (sx >= nx) sx = x;   // outflow: zero gradient
        j = (sz * ny + sy) * nx + sx;
    }

    Cell other = Cells[j];
    if ((other.SolidMask & 1u) == 0) return Src[q * N + j];

    // the population arriving from the wall; o points from this node into the solid
    int o = OPP[q];
    float fo = Src[o * N + i];
    float fin = fo;
    bool known = false;
    float delta = 0;
    if (wb >= 0) { float d = Wall[wb + o]; if (d >= 0) { known = true; delta = d; } }
    if ((Flags & F_WD) != 0)
    {
        float d0 = me.Wd, d1 = other.Wd;
        if (d0 > 0 && d1 < 0) { known = true; delta = max(1e-3, min(1.0, d0 / (d0 - d1))); }
    }

    if (known)
    {
        if (delta < 0.5)
        {
            int ax = x + CX[q], ay = y + CY[q], az = z + CZ[q];
            if (ax >= 0 && ay >= 0 && az >= 0 && ax < nx && ay < ny && az < nz)
            {
                int a = (az * ny + ay) * nx + ax;
                if ((Cells[a].SolidMask & 1u) == 0) fin = 2 * delta * fo + (1 - 2 * delta) * Src[o * N + a];
            }
        }
        else fin = fo / (2 * delta) + (2 * delta - 1) / (2 * delta) * Src[q * N + i];
    }

    float uwx = 0, uwy = 0, uwz = 0;
    if ((Flags & F_FLOOR) != 0 && (other.SolidMask & 4u) != 0 && CZ[q] > 0)
        fin = Src[MZ[q] * N + i] + rhoI * (((Flags & F_WV) != 0 ? 6 * WQ[q] * other.Wz : 0) - 0.5 * (CX[q] * Taken.x + CY[q] * Taken.y));
    else if ((Flags & F_WV) != 0)
    {
        uwx = other.Wx;
        uwy = other.Wy;
        uwz = other.Wz;
        if (uwx != 0 || uwy != 0 || uwz != 0) ByMoving = true;
        float cu = CX[q] * uwx + CY[q] * uwy + CZ[q] * uwz;
        if (cu != 0)
        {
            float add = 6 * WQ[q] * rhoI * cu;
            if (known && delta >= 0.5) add /= 2 * delta;
            fin += add;
        }
    }

    if ((other.SolidMask & 2u) != 0 && link >= 0)
    {
        // the momentum the link gives the body (Mei; on a moving wall Wen's Galilean-invariant form), less the ambient pressure's in a world box
        float mom = fo + fin, slip = fo - fin;
        if ((Flags & F_BOX) != 0) mom -= 2 * WQ[o];
        float3 lf = float3(CX[o] * mom - uwx * slip, CY[o] * mom - uwy * slip, CZ[o] * mom - uwz * slip);
        int pc = other.Owner;
        Links[link * 18 + q - 1] = float4(lf, asfloat(Pieces > 0 && pc >= 0 && pc < (int)Pieces ? pc : -1));
    }

    return fin;
}

[numthreads(64, 1, 1)]
void Step(uint3 id : SV_DispatchThreadID)
{
    uint i = CellOf(id);
    if (i >= N) return;
    Cell me = Cells[i];
    if ((me.SolidMask & 1u) != 0)
    {
        [unroll] for (int q0 = 0; q0 < 19; q0++) Dst[q0 * N + i] = 0;
        return;
    }

    int x = (int)(i % NX), y = (int)((i / NX) % NY), z = (int)(i / (NX * NY));
    int nx = (int)NX, ny = (int)NY, nz = (int)NZ;
    bool perZ = (Flags & F_PERZ) != 0;
    bool inner = z > 0 && z < nz - 1 && y > 0 && y < ny - 1 && x > 0 && x < nx - 1;
    int wb = (Flags & F_WALLBASE) != 0 ? me.WallBase : -1;
    int link = LinkOf[i];
    if (link >= 0)
    {
        [unroll] for (int k = 0; k < 18; k++) Links[link * 18 + k] = float4(0, 0, 0, asfloat(-1));
    }

    float rhoI = Macro[i], uxI = Macro[N + i], uyI = Macro[2 * N + i], uzI = Macro[3 * N + i];
    uint zou = 0;
    Taken = float2(0, 0);
    ByMoving = false;
    if ((Flags & F_FLOOR) != 0 && z > 0)
    {
        Cell under = Cells[i - NX * NY];
        if ((under.SolidMask & 5u) == 5u)
        {
            float2 r = float2(uxI, uyI);
            if ((Flags & F_WV) != 0) r -= float2(under.Wx, under.Wy);
            float along = length(r), nu = (Tau0 - 0.5) / 3;
            if (along > 1e-9) Taken = r / along * (0.5 * along > 139 * nu ? pow(along / 8.3, 1.75) * pow(2 * nu, 0.25) : 2 * nu * along);
        }
    }

    float f[19];
    [loop] for (int q = 0; q < 19; q++) f[q] = Pull(q, i, x, y, z, inner, me, wb, link, rhoI, uxI, uyI, uzI, zou);

    // the pressure faces, after streaming: the entering populations from the leaving ones
    uint held = countbits(zou);
    if (held > 1)
    {
        // where two such faces meet the edge rests at the mean of the pressures
        float mean = (((zou & 1u) != 0 ? RhoIn : 0) + ((zou & 2u) != 0 ? RhoOut : 0) + ((zou & 4u) != 0 ? RhoY0 : 0) + ((zou & 8u) != 0 ? RhoY1 : 0)
            + ((zou & 16u) != 0 ? RhoZ0 : 0) + ((zou & 32u) != 0 ? RhoZ1 : 0)) / held;
        [unroll] for (int qe = 0; qe < 19; qe++) f[qe] = WQ[qe] * mean;
    }
    else if (zou == 1u) ZouHeX(f, RhoIn, 1);
    else if (zou == 2u) ZouHeX(f, RhoOut, -1);
    else if (zou == 4u) ZouHe(f, RhoY0, 1, 1);
    else if (zou == 8u) ZouHe(f, RhoY1, 1, -1);
    else if (zou == 16u) ZouHe(f, RhoZ0, 2, 1);
    else if (zou == 32u) ZouHe(f, RhoZ1, 2, -1);

    float rho = 0, mx = 0, my = 0, mz = 0;
    [unroll] for (int q1 = 0; q1 < 19; q1++) { float v = f[q1]; rho += v; mx += CX[q1] * v; my += CY[q1] * v; mz += CZ[q1] * v; }
    float ux = mx / rho, uy = my / rho, uz = mz / rho;
    float uu = ux * ux + uy * uy + uz * uz;
    float fe[19];
    float pxx = 0, pyy = 0, pzz = 0, pxy = 0, pyz = 0, pzx = 0;
    [unroll] for (int q2 = 0; q2 < 19; q2++)
    {
        float cq = CX[q2] * ux + CY[q2] * uy + CZ[q2] * uz;
        fe[q2] = WQ[q2] * rho * (1 + 3 * cq + 4.5 * cq * cq - 1.5 * uu);
        float neq = f[q2] - fe[q2];
        pxx += CX[q2] * CX[q2] * neq;
        pyy += CY[q2] * CY[q2] * neq;
        pzz += CZ[q2] * CZ[q2] * neq;
        pxy += CX[q2] * CY[q2] * neq;
        pyz += CY[q2] * CZ[q2] * neq;
        pzx += CZ[q2] * CX[q2] * neq;
    }

    float t0 = Tau0;
    if (Sponge > 0)
    {
        int big = 0x3fffffff;
        int edge = min(min(min(y, ny - 1 - y), perZ ? big : min((Flags & F_SPONGEBOTTOM) != 0 ? z : big, nz - 1 - z)), min(x, nx - 1 - x));
        if (edge < Sponge)
        {
            float r = (Sponge - edge) / (float)Sponge;
            t0 = Tau0 + (TauSponge - Tau0) * r * r;
        }
    }

    float tau = t0;
    if (Cs > 0)
    {
        float qn = sqrt(pxx * pxx + pyy * pyy + pzz * pzz + 2 * (pxy * pxy + pyz * pyz + pzx * pzx));
        tau = 0.5 * (t0 + sqrt(t0 * t0 + Smag * qn / rho));
    }

    float keep = 1 - 1 / tau;
    bool reg = (Flags & F_REG) != 0;
    float3 back = ByMoving ? 0.2 * float3(uxI - ux, uyI - uy, uzI - uz) : float3(0, 0, 0);   // [dama] Lbm3D.Calm: a share of the step's jump given back
    float backU = ux * back.x + uy * back.y + uz * back.z;
    [unroll] for (int q3 = 0; q3 < 19; q3++)
    {
        float neq;
        if (reg)
        {
            float cx = CX[q3], cy = CY[q3], cz = CZ[q3];
            float qp = (cx * cx - 1.0 / 3) * pxx + (cy * cy - 1.0 / 3) * pyy + (cz * cz - 1.0 / 3) * pzz + 2 * (cx * cy * pxy + cy * cz * pyz + cz * cx * pzx);
            neq = 4.5 * WQ[q3] * qp;
        }
        else neq = f[q3] - fe[q3];
        float cb = CX[q3] * back.x + CY[q3] * back.y + CZ[q3] * back.z, cv = CX[q3] * ux + CY[q3] * uy + CZ[q3] * uz;
        Dst[q3 * N + i] = fe[q3] + keep * neq + 3 * WQ[q3] * rho * (cb + 3 * cv * cb - backU);
    }

    Macro[i] = rho;
    Macro[N + i] = ux;
    Macro[2 * N + i] = uy;
    Macro[3 * N + i] = uz;
}
";

        // Sums of the links' forces, a thread a block of them (BlockSums) or a block and part (PieceSums), over the cells in their order.
        private const string ReduceSource = @"
RWStructuredBuffer<float4> Links : register(u0);
RWStructuredBuffer<int> LinkCell : register(u1);
RWStructuredBuffer<float> Sums : register(u2);

[numthreads(64, 1, 1)]
void BlockSums(uint3 id : SV_DispatchThreadID)
{
    // Extra0 cells with links, Extra1 of them a block; Extra2: added to what the block held
    uint t = CellOf(id);
    int first = (int)t * Extra1, last = min(first + Extra1, Extra0);
    if (first >= last) return;
    float3 s = 0;
    for (int b = first; b < last; b++)
    {
        [unroll] for (int k = 0; k < 18; k++) s += Links[b * 18 + k].xyz;
    }

    if (Extra2 != 0) s += float3(Sums[3 * t], Sums[3 * t + 1], Sums[3 * t + 2]);
    Sums[3 * t] = s.x;
    Sums[3 * t + 1] = s.y;
    Sums[3 * t + 2] = s.z;
}

[numthreads(64, 1, 1)]
void PieceSums(uint3 id : SV_DispatchThreadID)
{
    uint t = CellOf(id);
    int first = (int)(t / Pieces) * Extra1, last = min(first + Extra1, Extra0);
    if (first >= last) return;
    int pc = (int)(t % Pieces);
    float3 fs = 0, ms = 0;
    for (int b = first; b < last; b++)
    {
        uint i = (uint)LinkCell[b];
        float x = (float)(i % NX), y = (float)((i / NX) % NY), zc = (float)(i / (NX * NY));
        [unroll] for (int k = 0; k < 18; k++)
        {
            float4 l = Links[b * 18 + k];
            if (asint(l.w) != pc) continue;
            int o = OPP[k + 1];
            float3 p = float3(x + 0.5 + 0.5 * CX[o], y + 0.5 + 0.5 * CY[o], zc + 0.5 + 0.5 * CZ[o]);
            fs += l.xyz;
            ms += float3(p.y * l.z - p.z * l.y, p.z * l.x - p.x * l.z, p.x * l.y - p.y * l.x);
        }
    }

    uint at = (uint)Extra2 + t * 6;
    Sums[at] = fs.x;
    Sums[at + 1] = fs.y;
    Sums[at + 2] = fs.z;
    Sums[at + 3] = ms.x;
    Sums[at + 4] = ms.y;
    Sums[at + 5] = ms.z;
}
";

        // Queued edits, one a thread, each on its own cell: Lbm3D.SetCell and Uncover (kind 0), AddMomentum (kind 1).
        // Lbm3D.Boost: every cell's velocity changed by (Ax, Ay, Az), its density and its stress kept.
        private const string BoostSource = @"
RWStructuredBuffer<float> Src : register(u0);
RWStructuredBuffer<float> Macro : register(u1);

[numthreads(64, 1, 1)]
void Boost(uint3 id : SV_DispatchThreadID)
{
    uint i = CellOf(id);
    if (i >= N) return;
    float rho = Macro[i], ux = Macro[N + i], uy = Macro[2 * N + i], uz = Macro[3 * N + i];
    float along = 1.5 * (2 * (ux * Ax + uy * Ay + uz * Az) + Ax * Ax + Ay * Ay + Az * Az);
    for (int q = 0; q < 19; q++)
    {
        float cu = CX[q] * ux + CY[q] * uy + CZ[q] * uz, cd = CX[q] * Ax + CY[q] * Ay + CZ[q] * Az;
        Src[q * N + i] = Src[q * N + i] + WQ[q] * rho * (3 * cd + 4.5 * cd * (2 * cu + cd) - along);
    }

    Macro[N + i] = ux + Ax;
    Macro[2 * N + i] = uy + Ay;
    Macro[3 * N + i] = uz + Az;
}
";

        private const string EditSource = @"
struct Op { int Cell; int Kind; float Rho; float Ux; float Uy; float Uz; int From; float P1; };

RWStructuredBuffer<float> Src : register(u0);
RWStructuredBuffer<Op> Ops : register(u1);

[numthreads(64, 1, 1)]
void Edit(uint3 id : SV_DispatchThreadID)
{
    uint t = CellOf(id);
    if (t >= (uint)Extra0) return;
    Op op = Ops[t];
    uint i = (uint)op.Cell;
    if (op.Kind == 2)
    {
        for (int q = 0; q < 19; q++)
        {
            float sum = 0, count = 0;
            for (int k = 1; k < 7; k++)
            {
                if ((op.From & (1 << k)) == 0) continue;
                sum += Src[q * N + (uint)(op.Cell + CX[k] + (int)NX * (CY[k] + (int)NY * CZ[k]))];
                count += 1;
            }

            Src[q * N + i] = sum / max(count, 1);
        }

        return;
    }

    if (op.Kind == 0)
    {
        [unroll] for (int q = 0; q < 19; q++) Src[q * N + i] = Eq(q, op.Rho, op.Ux, op.Uy, op.Uz);
    }
    else
    {
        float rho = 0;   // its own: no collision changes it
        [unroll] for (int q1 = 0; q1 < 19; q1++) rho += Src[q1 * N + i];
        [unroll] for (int q2 = 1; q2 < 19; q2++)
        {
            float cu = CX[q2] * op.Ux + CY[q2] * op.Uy + CZ[q2] * op.Uz;
            if (cu != 0) Src[q2 * N + i] += 3 * WQ[q2] * rho * cu;
        }
    }
}
";

        // [hava-testere] Lbm3D.Settle: Pad1 of each cell's stress taken from how the air's speed changes round it.
        private const string SettleSource = @"
struct Cell { uint SolidMask; int WallBase; int Owner; float Wd; float Wx; float Wy; float Wz; int NestAt; };

RWStructuredBuffer<float> Src : register(u0);
RWStructuredBuffer<float> Macro : register(u1);
RWStructuredBuffer<Cell> Cells : register(u2);

float3 Speed(uint j) { return float3(Macro[N + j], Macro[2 * N + j], Macro[3 * N + j]); }

[numthreads(64, 1, 1)]
void Settle(uint3 id : SV_DispatchThreadID)
{
    uint i = CellOf(id);
    if (i >= N) return;
    uint x = i % NX, y = (i / NX) % NY, z = i / (NX * NY), sz = NX * NY;
    if (x == 0 || y == 0 || z == 0 || x == NX - 1 || y == NY - 1 || z == NZ - 1) return;
    if (((Cells[i].SolidMask | Cells[i - 1].SolidMask | Cells[i + 1].SolidMask | Cells[i - NX].SolidMask | Cells[i + NX].SolidMask | Cells[i - sz].SolidMask | Cells[i + sz].SolidMask) & 1u) != 0) return;
    float3 dx = 0.5 * (Speed(i + 1) - Speed(i - 1)), dy = 0.5 * (Speed(i + NX) - Speed(i - NX)), dz = 0.5 * (Speed(i + sz) - Speed(i - sz)), u = Speed(i);
    float rho = Macro[i], xx = dx.x, yy = dy.y, zz = dz.z, xy = 0.5 * (dx.y + dy.x), yz = 0.5 * (dy.z + dz.y), zx = 0.5 * (dz.x + dx.z);
    float tau = Tau0 + 3 * Cs * Cs * sqrt(2 * (xx * xx + yy * yy + zz * zz + 2 * (xy * xy + yz * yz + zx * zx))), t = -2.0 / 3 * rho * (tau - 1);
    float f[19];
    [unroll] for (int q = 1; q < 19; q++) f[q] = Src[q * N + i];
    float a = f[7] + f[8], b = f[9] + f[10], c = f[11] + f[12], d = f[13] + f[14], e = f[15] + f[16], g = f[17] + f[18];
    float third = rho / 3;
    xx = Pad1 * (t * xx - (f[1] + f[2] + a + b + c + d - third - rho * u.x * u.x));
    yy = Pad1 * (t * yy - (f[3] + f[4] + a + b + e + g - third - rho * u.y * u.y));
    zz = Pad1 * (t * zz - (f[5] + f[6] + c + d + e + g - third - rho * u.z * u.z));
    xy = Pad1 * (t * xy - (a - b - rho * u.x * u.y));
    zx = Pad1 * (t * zx - (c - d - rho * u.z * u.x));
    yz = Pad1 * (t * yz - (e - g - rho * u.y * u.z));
    float sum = (xx + yy + zz) / 3;
    Src[i] = Src[i] - 1.5 * sum;
    [unroll] for (int k = 1; k < 19; k++)
        Src[k * N + i] = f[k] + 4.5 * WQ[k] * (CX[k] * CX[k] * xx + CY[k] * CY[k] * yy + CZ[k] * CZ[k] * zz + 2 * (CX[k] * CY[k] * xy + CY[k] * CZ[k] * yz + CZ[k] * CX[k] * zx) - sum);
}
";

        // [hava-hiz] Keep: the fields as they are. Enter: LbmNest.At, the coarse box's air just outside each face cell of the nested one
        // (Extra0..2 the coarse box's size; Extra3, Sponge, Pieces the nested one's first cell in it; Tau0 the time; Cs the face cells' count).
        private const string EnterSource = @"
struct Cell { uint SolidMask; int WallBase; int Owner; float Wd; float Wx; float Wy; float Wz; int NestAt; };

RWStructuredBuffer<float> Now : register(u0);
RWStructuredBuffer<float> Last : register(u1);
RWStructuredBuffer<Cell> CoarseCells : register(u2);
RWStructuredBuffer<int> FaceCell : register(u3);
RWStructuredBuffer<float4> Air : register(u4);

// [iki-yonlu-kutu] Take: Now and CoarseCells the finer box's (Extra0..2 its size), Last the fields, CellsHere the cells and Src the populations of the box round it
RWStructuredBuffer<Cell> CellsHere : register(u3);
RWStructuredBuffer<float> Src : register(u4);

// the mean of a coarse cell's eight finer ones: density, velocity (density 0: all solid)
float4 Mean(int3 c)
{
    uint n = (uint)(Extra0 * Extra1 * Extra2);
    float more = 0, count = 0;
    float3 m = 0;
    for (int k = 0; k < 8; k++)
    {
        uint j = (uint)(((2 * c.z + (k >> 2)) * Extra1 + 2 * c.y + (k >> 1 & 1)) * Extra0 + 2 * c.x + (k & 1));
        if ((CoarseCells[j].SolidMask & 1u) != 0) continue;
        float r = Now[j];
        more += r - 1;
        count += 1;
        m += r * float3(Now[n + j], Now[2 * n + j], Now[3 * n + j]);
    }

    return count == 0 ? 0 : float4(1 + more / count, m / (count + more));
}

float3 Slope(float4 up, float4 here, float4 down)
{
    bool a = up.x > 0, b = down.x > 0;
    return a && b ? 0.5 * (up.yzw - down.yzw) : a ? up.yzw - here.yzw : b ? here.yzw - down.yzw : 0;
}

[numthreads(64, 1, 1)]
void Take(uint3 id : SV_DispatchThreadID)
{
    uint t = CellOf(id);
    int3 inner = int3(Extra0, Extra1, Extra2) / 2 - 2;
    if (t >= (uint)(inner.x * inner.y * inner.z)) return;
    int3 c = int3(t % (uint)inner.x, t / (uint)inner.x % (uint)inner.y, t / (uint)(inner.x * inner.y)) + 1;
    uint i = (uint)((((int)Pieces + c.z) * (int)NY + Sponge + c.y) * (int)NX + Extra3 + c.x);
    if ((CellsHere[i].SolidMask & 1u) != 0) return;
    float4 me = Mean(c);
    if (me.x == 0) return;
    int2 e = int2(1, 0);
    float3 dx = Slope(Mean(c + e.xyy), me, Mean(c - e.xyy)), dy = Slope(Mean(c + e.yxy), me, Mean(c - e.yxy)), dz = Slope(Mean(c + e.yyx), me, Mean(c - e.yyx));
    float xy = 0.5 * (dy.x + dx.y), xz = 0.5 * (dz.x + dx.z), yz = 0.5 * (dz.y + dy.z), third = (dx.x + dy.y + dz.z) / 3;
    float tau = Tau0 + 3 * Cs * Cs * sqrt(2 * (dx.x * dx.x + dy.y * dy.y + dz.z * dz.z + 2 * (xy * xy + xz * xz + yz * yz)));
    [unroll] for (int q = 0; q < 19; q++)
    {
        float s = CX[q] * CX[q] * dx.x + CY[q] * CY[q] * dy.y + CZ[q] * CZ[q] * dz.z + 2 * (CX[q] * CY[q] * xy + CX[q] * CZ[q] * xz + CY[q] * CZ[q] * yz);
        Src[q * N + i] = Eq(q, me.x, me.y, me.z, me.w) - 3 * WQ[q] * me.x * (tau - 1) * (s - third);
    }

    Last[i] = me.x;
    Last[N + i] = me.y;
    Last[2 * N + i] = me.z;
    Last[3 * N + i] = me.w;
}

[numthreads(64, 1, 1)]
void Keep(uint3 id : SV_DispatchThreadID)
{
    uint i = CellOf(id);
    if (i >= N) return;
    [unroll] for (uint k = 0; k < 4; k++) Last[k * N + i] = Now[k * N + i];
}

float Beyond(int at, int count) { return at == 0 ? at - 0.5 : at == count - 1 ? at + 0.5 : at; }

float3 SpeedThen(int3 a)
{
    uint n = (uint)(Extra0 * Extra1 * Extra2), j = (uint)((a.z * Extra1 + a.y) * Extra0 + a.x);
    float3 last = float3(Last[n + j], Last[2 * n + j], Last[3 * n + j]), now = float3(Now[n + j], Now[2 * n + j], Now[3 * n + j]);
    return last + Tau0 * (now - last);
}

bool Shut(int3 a) { return (CoarseCells[(uint)((a.z * Extra1 + a.y) * Extra0 + a.x)].SolidMask & 1u) != 0; }

// LbmNest.Beyond: what stands for the air's speed in the solid cell a, corner o of the eight (w: over how many axes)
float4 Beyond(int3 a, int3 o)
{
    int3 size = int3(Extra0, Extra1, Extra2);
    float4 sum = 0;
    [unroll] for (int axis = 0; axis < 3; axis++)
    {
        int3 way = int3(axis == 0, axis == 1, axis == 2) * (o[axis] != 0 ? -1 : 1), near = a + way, far = near + way;
        if (any(far < 0) || any(far >= size) || Shut(near) || Shut(far)) continue;
        sum += float4(2 * SpeedThen(near) - SpeedThen(far), 1);
    }

    return sum.w > 0 ? float4(sum.xyz / sum.w, sum.w) : 0;
}

[numthreads(64, 1, 1)]
void Enter(uint3 id : SV_DispatchThreadID)
{
    uint k = CellOf(id);
    if (k >= (uint)asint(Cs)) return;
    int i = FaceCell[k];
    int x = i % (int)NX, y = i / (int)NX % (int)NY, z = i / (int)(NX * NY);
    float3 g = float3(Beyond(x, (int)NX), Beyond(y, (int)NY), Beyond(z, (int)NZ));
    float3 p = float3(Extra3, Sponge, (int)Pieces) + (g + 0.5) / 2 - 0.5;
    int3 c = (int3)floor(p), size = int3(Extra0, Extra1, Extra2);
    float3 f = p - c;
    uint n = (uint)(Extra0 * Extra1 * Extra2);
    float4 air = 0;
    float3 wall = 0, beyond = 0;
    float open = 0, shut = 0;
    for (int q = 0; q < 8; q++)
    {
        int3 o = int3(q & 1, (q >> 1) & 1, (q >> 2) & 1);
        int3 a = clamp(c + o, int3(0, 0, 0), size - 1);
        uint j = (uint)((a.z * Extra1 + a.y) * Extra0 + a.x);
        float3 s = o != 0 ? f : 1 - f;
        float w = s.x * s.y * s.z;
        Cell me = CoarseCells[j];
        bool solid = (me.SolidMask & 1u) != 0;
        float4 last = float4(Last[j], Last[n + j], Last[2 * n + j], Last[3 * n + j]);
        float4 now = float4(Now[j], Now[n + j], Now[2 * n + j], Now[3 * n + j]);
        air += solid ? 0 : w * (last + Tau0 * (now - last));
        open += solid ? 0 : w;
        if (!solid || w == 0) continue;
        float4 b = Beyond(a, o);
        if (b.w > 0)
        {
            beyond += w * b.xyz;
            continue;
        }

        wall += w * float3(me.Wx, me.Wy, me.Wz);
        shut += w;
    }

    if (open < 1e-6) air = float4(1, 0, 0, 0);
    else
    {
        air /= float4(open, 1, 1, 1);
        air.yzw = (open - shut) / open * air.yzw + 2 * wall + beyond;
    }

    Air[k] = air;
}
";

        // [hava-hiz] Sample: AirGrid.AirAt, the air's speed between the cells' middles (a solid cell's is its wall's).
        private const string SampleSource = @"
struct Cell { uint SolidMask; int WallBase; int Owner; float Wd; float Wx; float Wy; float Wz; int NestAt; };

RWStructuredBuffer<float> Macro : register(u0);
RWStructuredBuffer<Cell> Cells : register(u1);
RWStructuredBuffer<float4> Places : register(u2);
RWStructuredBuffer<float4> Speeds : register(u3);

[numthreads(64, 1, 1)]
void Sample(uint3 id : SV_DispatchThreadID)
{
    uint t = CellOf(id);
    if (t >= (uint)Extra0) return;
    float3 p = Places[t].xyz;
    int3 c = clamp((int3)p, int3(0, 0, 0), int3(NX, NY, NZ) - 2);
    float3 f = p - c, v = 0;
    for (int q = 0; q < 8; q++)
    {
        int3 o = int3(q & 1, (q >> 1) & 1, (q >> 2) & 1);
        uint m = (uint)(((c.z + o.z) * (int)NY + c.y + o.y) * (int)NX + c.x + o.x);
        float3 s = o != 0 ? f : 1 - f;
        Cell me = Cells[m];
        float3 air = float3(Macro[N + m], Macro[2 * N + m], Macro[3 * N + m]);
        v += s.x * s.y * s.z * ((me.SolidMask & 1u) != 0 ? float3(me.Wx, me.Wy, me.Wz) : air);
    }

    Speeds[t] = float4(v, 0);
}
";

        // Lbm3D.Shift: cell (x, y, z) takes the populations at (x + sx, y + sy, z + sz), the ambient air's where it enters.
        private const string ShiftSource = @"
RWStructuredBuffer<float> Src : register(u0);
RWStructuredBuffer<float> Dst : register(u1);

[numthreads(64, 1, 1)]
void Shift(uint3 id : SV_DispatchThreadID)
{
    uint i = CellOf(id);
    if (i >= N) return;
    int x = (int)(i % NX), y = (int)((i / NX) % NY), z = (int)(i / (NX * NY));
    int ox = x + Extra0, oy = y + Extra1, oz = z + Extra2;
    bool inside = ox >= 0 && oy >= 0 && oz >= 0 && ox < (int)NX && oy < (int)NY && oz < (int)NZ;
    uint o = inside ? (uint)((oz * (int)NY + oy) * (int)NX + ox) : 0;
    [unroll] for (int q = 0; q < 19; q++) Dst[q * N + i] = inside ? Src[q * N + o] : Eq(q, 1, Ax, Ay, Az);
}
";
    }
}
