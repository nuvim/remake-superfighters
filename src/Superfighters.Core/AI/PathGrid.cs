using Superfighters.Content.Models;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.AI;

public enum PathBindKind : byte
{
    Road = 0,
    Jump = 1,
    SprintJump = 2,
    CloudDown = 3,
    Dive = 4,
    Ladder = 5,
    Portal = 6,
    Roll = 7
}

public sealed class PathGridNode
{
    public int Index { get; init; }
    public double BaseX { get; init; }
    public double BaseY { get; init; }
    public double PosX { get; set; }
    public double PosY { get; set; }
    public double SpeedX { get; set; }
    public double SpeedY { get; set; }
    public B2Body? ParentBody { get; init; }
    public B2Vec2 ParentLocalMeters { get; init; }
    public string? Tag { get; init; }
    public bool Disabled { get; set; }
    public bool IsEndNode { get; set; } = true;
    public bool InFire { get; set; }
    public bool IsHazard { get; set; }
    public bool Avoid => InFire || IsHazard || Disabled;
    public List<PathGridBind> Outgoing { get; } = new();
}

public sealed class PathGridBind
{
    public PathGridNode Source { get; init; } = null!;
    public PathGridNode Target { get; init; } = null!;
    public PathBindKind Kind { get; init; }
    public bool IsDynamic { get; init; }
    public double BaseCost { get; init; }
    public bool Blocked { get; set; }

    /// <summary>
    /// Exact port of Flash Code/Data/PathBind.as:52-115.
    /// Returns true when a dynamic elevator edge is aligned closely enough to cross safely.
    /// </summary>
    public bool IsTargetCloseEnough()
    {
        if (!IsDynamic) return true;

        bool canCross = true;
        double dx = Math.Abs(Source.PosX - (Target.PosX + Target.SpeedX * 2.0));
        double dy = Math.Abs(Source.PosY - Target.PosY);

        if (Target.SpeedY < -0.05 && Target.PosY + 4.0 < Source.PosY)
            canCross = false;
        if ((Source.SpeedX > 0.1 && Target.PosX < Source.PosX) ||
            (Source.SpeedX < -0.1 && Target.PosX > Source.PosX))
            canCross = false;

        return Kind switch
        {
            PathBindKind.Road => canCross && dx < 26.0 && dy < 22.0,
            PathBindKind.Jump => canCross && dx < 28.0 && dy <= 28.0,
            PathBindKind.SprintJump => canCross && dx < 64.0 && dy <= 28.0,
            PathBindKind.Dive => dx < 95.0 && Target.PosY >= Source.PosY - 12.0,
            _ => canCross && dx < 40.0 && dy < 28.0
        };
    }
}

public readonly record struct PathStep(PathGridNode Node, PathGridBind? IncomingBind);

/// <summary>
/// Deterministic, zero-allocation-per-query navigation graph mirroring Flash Code/Handler/PathGrid.as.
/// Loads canonical Flash MapDef.PathGrid data (including dynamic moving elevator nodes) and builds
/// an automatic geometric fallback grid for custom community mod maps that omit explicit PathGrid data.
/// </summary>
public sealed class PathGrid
{
    public IReadOnlyList<PathGridNode> Nodes => _nodes;
    public IReadOnlyList<PathGridBind> Binds => _binds;

    private readonly List<PathGridNode> _nodes = new();
    private readonly List<PathGridBind> _binds = new();
    private readonly List<PathGridNode> _dynamicNodes = new();

    // Pre-allocated A* scratch buffers (zero heap allocation per path query)
    private double[] _gScore = Array.Empty<double>();
    private double[] _fScore = Array.Empty<double>();
    private int[] _parentNode = Array.Empty<int>();
    private PathGridBind?[] _parentBind = Array.Empty<PathGridBind?>();
    private bool[] _closed = Array.Empty<bool>();
    private bool[] _inOpen = Array.Empty<bool>();
    private readonly List<int> _open = new(128);
    private readonly List<int> _reachable = new(128);

    private int _lastDynamicUpdateTick = -1;
    private int _lastHazardAnalyzeTick = -100;

    public static PathGrid BuildFor(MapRuntime runtime)
    {
        var grid = new PathGrid();
        var def = runtime.Map.PathGrid;
        if (def != null && def.Nodes.Count > 0)
        {
            grid.LoadFromDef(def, runtime);
        }
        else
        {
            grid.BuildFallbackFromGeometry(runtime);
        }
        grid.AllocateScratch();
        return grid;
    }

    private void LoadFromDef(PathGridDef def, MapRuntime runtime)
    {
        for (int i = 0; i < def.Nodes.Count; i++)
        {
            var nd = def.Nodes[i];
            B2Body? parent = null;
            B2Vec2 local = B2Vec2.Zero;
            if (!string.IsNullOrWhiteSpace(nd.ParentVarName) &&
                runtime.NamedBodies.TryGetValue(nd.ParentVarName, out var found) &&
                !found.IsDestroyed)
            {
                parent = found;
                var worldPt = new B2Vec2(nd.X / B2Settings.PixelsPerMeter, nd.Y / B2Settings.PixelsPerMeter);
                var pPos = parent.GetPosition();
                local = new B2Vec2(worldPt.X - pPos.X, worldPt.Y - pPos.Y);
            }

            var node = new PathGridNode
            {
                Index = i,
                BaseX = nd.X,
                BaseY = nd.Y,
                PosX = nd.X,
                PosY = nd.Y,
                ParentBody = parent,
                ParentLocalMeters = local,
                Tag = nd.Tag
            };
            _nodes.Add(node);
            if (parent != null) _dynamicNodes.Add(node);
        }

        for (int i = 0; i < def.Binds.Count; i++)
        {
            var bd = def.Binds[i];
            if (bd.FromId < 0 || bd.FromId >= _nodes.Count || bd.ToId < 0 || bd.ToId >= _nodes.Count)
                continue;
            var src = _nodes[bd.FromId];
            var dst = _nodes[bd.ToId];
            var kind = ParseKind(bd.Kind);
            double cost = bd.Cost > 0 ? bd.Cost : ComputeCost(src, dst, kind);
            AddBindInternal(src, dst, kind, bd.IsDynamic || src.ParentBody != null || dst.ParentBody != null, cost);
            if (bd.Bidirectional)
                AddBindInternal(dst, src, kind, bd.IsDynamic || src.ParentBody != null || dst.ParentBody != null, cost);
        }

        // Flash PathNode.UpdateIsEndNode(): interior portal exit-only dummy nodes shouldn't terminate normal paths
        for (int i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            bool hasNonPortal = false;
            for (int k = 0; k < n.Outgoing.Count; k++)
            {
                if (n.Outgoing[k].Kind != PathBindKind.Portal)
                {
                    hasNonPortal = true;
                    break;
                }
            }
            n.IsEndNode = hasNonPortal || n.Outgoing.Count == 0;
        }
    }

    private void BuildFallbackFromGeometry(MapRuntime runtime)
    {
        var map = runtime.Map;
        // Sample flat walkable tops of GroundBoxes & CLOUD platforms every ~30 px
        foreach (var gb in map.GroundBoxes)
        {
            if (gb.Tags.Contains("LADDER")) continue;
            if (Math.Abs(gb.Angle) > 0.15) continue;
            double cx = gb.X * B2Settings.PixelsPerMeter;
            double cy = gb.Y * B2Settings.PixelsPerMeter;
            double w = gb.RawWidth * B2Settings.PixelsPerMeter;
            double h = gb.RawHeight * B2Settings.PixelsPerMeter;
            double topY = cy - h * 0.5 - 4.0;
            if (w < 14.0) continue;

            int steps = Math.Max(1, (int)Math.Round(w / 32.0));
            double startX = cx - w * 0.5 + 8.0;
            double endX = cx + w * 0.5 - 8.0;
            int prevIdx = -1;
            for (int s = 0; s <= steps; s++)
            {
                double x = steps == 0 ? cx : startX + (endX - startX) * (s / (double)steps);
                if (runtime.HitMask.HitTestWorldOnly(x, topY - 8.0)) continue;
                int idx = _nodes.Count;
                _nodes.Add(new PathGridNode { Index = idx, BaseX = x, BaseY = topY, PosX = x, PosY = topY });
                if (prevIdx >= 0)
                {
                    var a = _nodes[prevIdx];
                    var b = _nodes[idx];
                    double d = Math.Abs(b.PosX - a.PosX);
                    if (d <= 44.0)
                    {
                        AddBindInternal(a, b, PathBindKind.Road, false, d);
                        AddBindInternal(b, a, PathBindKind.Road, false, d);
                    }
                }
                prevIdx = idx;
            }
        }

        // Connect ladders, cloud drops, and nearby jumps
        for (int i = 0; i < _nodes.Count; i++)
        {
            var a = _nodes[i];
            for (int j = 0; j < _nodes.Count; j++)
            {
                if (i == j) continue;
                var b = _nodes[j];
                double dx = Math.Abs(b.PosX - a.PosX);
                double dy = b.PosY - a.PosY;
                if (dx <= 26.0 && dy is < -14.0 and >= -34.0)
                    AddBindInternal(a, b, PathBindKind.Jump, false, Math.Sqrt(dx * dx + dy * dy) * 1.15);
                else if (dx <= 20.0 && dy is > 14.0 and <= 90.0 && runtime.HitMask.HitTestCloud(a.PosX, a.PosY + 6.0))
                    AddBindInternal(a, b, PathBindKind.CloudDown, false, dy * 1.1);
                else if (dx is > 20.0 and <= 58.0 && Math.Abs(dy) <= 18.0)
                    AddBindInternal(a, b, PathBindKind.SprintJump, false, Math.Sqrt(dx * dx + dy * dy) * 1.3);
            }
        }
    }

    private void AddBindInternal(PathGridNode src, PathGridNode dst, PathBindKind kind, bool isDynamic, double cost)
    {
        var bind = new PathGridBind
        {
            Source = src,
            Target = dst,
            Kind = kind,
            IsDynamic = isDynamic,
            BaseCost = Math.Max(1.0, cost)
        };
        src.Outgoing.Add(bind);
        _binds.Add(bind);
    }

    private static PathBindKind ParseKind(string kind) => kind.ToUpperInvariant() switch
    {
        "ROAD" or "WALK" => PathBindKind.Road,
        "JUMP" or "CLOUD_UP" => PathBindKind.Jump,
        "SPRINTJUMP" or "SPRINT_JUMP" => PathBindKind.SprintJump,
        "CLOUDDOWN" or "CLOUD_DOWN" => PathBindKind.CloudDown,
        "DIVE" or "FALL" => PathBindKind.Dive,
        "LADDER" => PathBindKind.Ladder,
        "PORTAL" => PathBindKind.Portal,
        "ROLL" => PathBindKind.Roll,
        _ => PathBindKind.Road
    };

    private static double ComputeCost(PathGridNode a, PathGridNode b, PathBindKind kind)
    {
        if (kind == PathBindKind.Portal) return 15.0;
        double dx = b.BaseX - a.BaseX;
        double dy = b.BaseY - a.BaseY;
        return Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
    }

    private void AllocateScratch()
    {
        int n = _nodes.Count;
        _gScore = new double[n];
        _fScore = new double[n];
        _parentNode = new int[n];
        _parentBind = new PathGridBind?[n];
        _closed = new bool[n];
        _inOpen = new bool[n];
    }

    /// <summary>
    /// Updates elevator-parented nodes and periodically scans fires / armed hazards (100% deterministic).
    /// </summary>
    public void UpdateForTick(GameSimulation sim)
    {
        if (_lastDynamicUpdateTick != sim.Tick)
        {
            _lastDynamicUpdateTick = sim.Tick;
            for (int i = 0; i < _dynamicNodes.Count; i++)
            {
                var n = _dynamicNodes[i];
                var pb = n.ParentBody;
                if (pb == null || pb.IsDestroyed ||
                    (!string.IsNullOrEmpty(n.Tag) && sim.MapRuntime.RemovedPathTags.Contains(n.Tag)))
                {
                    n.Disabled = true;
                    n.IsHazard = true;
                    continue;
                }
                var pos = pb.GetPosition();
                double nx = (pos.X + n.ParentLocalMeters.X) * B2Settings.PixelsPerMeter;
                double ny = (pos.Y + n.ParentLocalMeters.Y) * B2Settings.PixelsPerMeter;
                n.SpeedX = nx - n.PosX;
                n.SpeedY = ny - n.PosY;
                n.PosX = nx;
                n.PosY = ny;
            }
        }

        // Analyze hazards & fires every 8 ticks (3 Hz, mirroring Flash PathGrid.AnalyzeGrid 500ms timer deterministically)
        if (sim.Tick - _lastHazardAnalyzeTick >= 8 || sim.Tick < _lastHazardAnalyzeTick)
        {
            _lastHazardAnalyzeTick = sim.Tick;
            AnalyzeHazards(sim);
        }
    }

    private void AnalyzeHazards(GameSimulation sim)
    {
        for (int i = 0; i < _nodes.Count; i++)
        {
            _nodes[i].InFire = false;
            _nodes[i].IsHazard = _nodes[i].Disabled;
        }

        // Mark nodes inside lethal environmental hazards (e.g. Hazardous acid pit)
        var hazards = sim.MapRuntime.Map.Hazards;
        for (int h = 0; h < hazards.Count; h++)
        {
            var hz = hazards[h];
            if (!hz.InstantKill || hz.KillYThreshold <= 0) continue;
            for (int i = 0; i < _nodes.Count; i++)
            {
                if (_nodes[i].PosY >= hz.BubbleY - 6.0)
                    _nodes[i].IsHazard = true;
            }
        }

        // Mark nodes inside active ground/object fires
        var fires = sim.Fires.Nodes;
        for (int f = 0; f < fires.Count; f++)
        {
            var fn = fires[f];
            if (fn.Completed || fn.BurnPlayerTarget != null) continue;
            double r = fn.Radius + 14.0;
            double rSq = r * r;
            for (int i = 0; i < _nodes.Count; i++)
            {
                var n = _nodes[i];
                double dx = n.PosX - fn.PosX;
                double dy = (n.PosY + 2.0) - fn.PosY;
                if (dx * dx + dy * dy <= rSq)
                    n.InFire = true;
            }
        }

        // Mark nodes near active thrown grenades/molotovs or burning/critical explosives
        var bodies = sim.World.Bodies;
        for (int b = 0; b < bodies.Count; b++)
        {
            var body = bodies[b];
            if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd) continue;
            bool dangerous = bd.PremadeType is "GRENADE_THROWN" or "MOLOTOV_THROWN" ||
                             (bd.IsExplosive && (bd.ObjectOnFire || bd.PremadeType == "BARREL_WRECK" || (bd.MaxHp > 0 && bd.Hp <= bd.MaxHp * 0.35)));
            if (!dangerous) continue;

            var pos = body.GetPosition() * B2Settings.PixelsPerMeter;
            for (int i = 0; i < _nodes.Count; i++)
            {
                var n = _nodes[i];
                if (Math.Abs(pos.X - n.PosX) <= 42.0 && Math.Abs(pos.Y - n.PosY) <= 42.0)
                    n.IsHazard = true;
            }
        }
    }

    /// <summary>
    /// Nearest PathNode matching Flash PathGrid.GetNodeAt(x, y, maxRadius=220).
    /// Strongly prefers nodes at or slightly below the query height so fighters don't snap to ceilings.
    /// </summary>
    public int FindNearestNode(double xPx, double yPx, double maxDist = 220.0, bool requireEndNode = false)
    {
        int best = -1;
        double bestScore = maxDist;
        for (int i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            if (n.Disabled) continue;
            if (requireEndNode && !n.IsEndNode) continue;
            if (yPx > n.PosY + 24.0) continue; // Flash: param2 < node.PosY + 20
            double dx = n.PosX - xPx;
            double dy = n.PosY - yPx;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < bestScore)
            {
                bestScore = d;
                best = i;
            }
        }

        if (best >= 0) return best;

        // Relax vertical bias when fighter is airborne above/below a node
        bestScore = maxDist * 1.5;
        for (int i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            if (n.Disabled) continue;
            if (requireEndNode && !n.IsEndNode) continue;
            double dx = n.PosX - xPx;
            double dy = n.PosY - yPx;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < bestScore)
            {
                bestScore = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// Zero-allocation deterministic A* returning path steps in forward order [firstMove .. goal].
    /// </summary>
    public bool FindPath(int startIdx, int goalIdx, List<PathStep> outPath, bool allowHazardNodes = false)
    {
        outPath.Clear();
        int n = _nodes.Count;
        if (startIdx < 0 || startIdx >= n || goalIdx < 0 || goalIdx >= n)
            return false;
        if (startIdx == goalIdx)
            return true;

        var goal = _nodes[goalIdx];
        for (int i = 0; i < n; i++)
        {
            _gScore[i] = double.PositiveInfinity;
            _fScore[i] = double.PositiveInfinity;
            _parentNode[i] = -1;
            _parentBind[i] = null;
            _closed[i] = false;
            _inOpen[i] = false;
        }
        _open.Clear();
        _reachable.Clear();

        _gScore[startIdx] = 0.0;
        _fScore[startIdx] = Heuristic(_nodes[startIdx], goal);
        _open.Add(startIdx);
        _inOpen[startIdx] = true;

        bool escapingHazard = _nodes[startIdx].Avoid && !allowHazardNodes;

        while (_open.Count > 0)
        {
            // Pop lowest fScore deterministically (tie-break on node index)
            int bestOpenPos = 0;
            int currIdx = _open[0];
            double bestF = _fScore[currIdx];
            for (int k = 1; k < _open.Count; k++)
            {
                int cand = _open[k];
                double cf = _fScore[cand];
                if (cf < bestF - 1e-6 || (Math.Abs(cf - bestF) <= 1e-6 && cand < currIdx))
                {
                    bestF = cf;
                    currIdx = cand;
                    bestOpenPos = k;
                }
            }

            _open.RemoveAt(bestOpenPos);
            _inOpen[currIdx] = false;
            _closed[currIdx] = true;
            _reachable.Add(currIdx);

            var curr = _nodes[currIdx];
            if (currIdx == goalIdx || (escapingHazard && currIdx != startIdx && curr.IsEndNode && !curr.Avoid))
            {
                ReconstructPath(startIdx, currIdx, outPath);
                return outPath.Count > 0;
            }

            var outgoing = curr.Outgoing;
            for (int e = 0; e < outgoing.Count; e++)
            {
                var bind = outgoing[e];
                if (bind.Blocked) continue;
                int nextIdx = bind.Target.Index;
                if (_closed[nextIdx]) continue;

                var next = bind.Target;
                if (next.Disabled) continue;
                double stepCost = bind.BaseCost;
                if (bind.IsDynamic) stepCost += 22.0; // slight preference for direct stairs/ladders when equal
                if (next.Avoid)
                {
                    if (!allowHazardNodes && !escapingHazard && nextIdx != goalIdx)
                        stepCost += 190.0; // strong penalty rather than blind dead-end
                    else
                        stepCost += 40.0;
                }

                double tentativeG = _gScore[currIdx] + stepCost;
                if (tentativeG < _gScore[nextIdx])
                {
                    _parentNode[nextIdx] = currIdx;
                    _parentBind[nextIdx] = bind;
                    _gScore[nextIdx] = tentativeG;
                    _fScore[nextIdx] = tentativeG + (escapingHazard ? 0.0 : Heuristic(next, goal));
                    if (!_inOpen[nextIdx])
                    {
                        _open.Add(nextIdx);
                        _inOpen[nextIdx] = true;
                    }
                }
            }
        }

        return false;
    }

    public IReadOnlyList<int> LastReachableNodes => _reachable;

    private void ReconstructPath(int startIdx, int endIdx, List<PathStep> outPath)
    {
        int curr = endIdx;
        int guard = _nodes.Count + 2;
        while (curr != startIdx && curr >= 0 && guard-- > 0)
        {
            outPath.Add(new PathStep(_nodes[curr], _parentBind[curr]));
            curr = _parentNode[curr];
        }
        outPath.Reverse();
    }

    private static double Heuristic(PathGridNode a, PathGridNode b)
    {
        // Under-estimate because portals allow instant teleports across floors
        double dx = Math.Abs(b.PosX - a.PosX);
        double dy = Math.Abs(b.PosY - a.PosY);
        return Math.Sqrt(dx * dx + dy * dy) * 0.5;
    }
}
