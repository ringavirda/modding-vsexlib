using System;
using System.Collections.Generic;
using ExpandedLib.Industry.Pipes;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>
/// The torque path of the "mpshaft" store: after a step, the net external torque of every node and the torque each
/// joint carries, by subtree sums over a rooted walk for a tree and by stiffness for a ring.
/// </summary>
internal sealed partial class MpShaftStore {
  private readonly PipeFlowSolver _solver = new();

  private int _topology;
  private int _pathTopology = -1;
  private int[] _component = [];
  private int[] _componentNodes = [];
  private int[] _componentEdges = [];
  private int[] _adjacencyStart = [];
  private int[] _adjacencyEdge = [];
  private int[] _loopEdge = [];
  private int[] _loopFrom = [];
  private int[] _loopTo = [];
  private int[] _loopGround = [];
  private int[] _roots = [];
  private int[] _order = [];
  private int[] _parentEdge = [];
  private int[] _parentNode = [];
  private int _orderLength;
  private double[] _injection = [];
  private double[] _angle = [];
  private float[] _net = new float[16];
  private float[] _netActive = new float[4];
  private float[] _netResist = new float[4];
  private float[] _rootWeight = [];
  private int[] _rootBest = [];
  private float[] _edgeTorque = [];
  private float[] _nodeTorque = new float[16];
  private float[] _nodeLoad = new float[16];
  private float[] _nodeResidual = new float[16];
  private float[] _nodeDeclared = new float[16];
  private double[] _sampledInjection = [];
  private double[] _declaredInjection = [];
  private float[] _edgeSampled = [];
  private float[] _edgeDeclared = [];

  /// <summary>How many times the ring solver's elimination order has been computed; it changes only with the joints.</summary>
  public int PathOrderBuilds => _solver.OrderBuilds;

  /// <summary>Net external torque at the node's own speed after the last <see cref="SolveTorquePath"/>, N*m: drive, load, standing, mesh loss and inertial reaction.</summary>
  public float NetTorque(int node) => _net[node];

  /// <summary>Torque joint <paramref name="edge"/> carried from its input node to its output node, in N*m at the group's reference speed; negative when it flows the other way. Joints count in the order <see cref="TryAddEdge"/> kept them.</summary>
  public float EdgeTorque(int edge) => _edgeTorque[edge];

  /// <summary>Torque the node's group can still deliver at the node's own speed after the last <see cref="Step"/>, N*m: the group's drive at rest, as the last step took it, and slip, less the opposing torque (load, standing, mesh loss) of every other node, taken over the node's ratio. Zero or more, and zero for a node of ratio 0.</summary>
  public float AvailableTorque(int node) {
    float n = MathF.Abs(_ratio[node]);
    if (n == 0f)
      return 0f;
    int g = _group[node];
    float active = 0f;
    float resist = 0f;
    for (int i = 0; i < _nodes; i++) {
      if (_group[i] != g)
        continue;
      active += _ratio[i] * (_driveRest[i] + _slip[i]);
      if (i != node)
        resist += MathF.Abs(_ratio[i]) * Opposing(i);
    }
    return MathF.Max(0f, MathF.Abs(active) - resist) / n;
  }

  /// <summary>The torque the node's whole group opposes its drive with after the last <see cref="Step"/>, N*m at the node's own speed: the load, standing torque and mesh loss of every node of the group, the node's own included, each taken over its ratio. Zero for a node of ratio 0.</summary>
  public float OpposingTorque(int node) {
    float n = MathF.Abs(_ratio[node]);
    if (n == 0f)
      return 0f;
    int g = _group[node];
    float resist = 0f;
    for (int i = 0; i < _nodes; i++)
      if (_group[i] == g)
        resist += MathF.Abs(_ratio[i]) * Opposing(i);
    return resist / n;
  }

  /// <summary>The largest torque any joint of the node carried, N*m at the node's own speed.</summary>
  public float NodeTorque(int node) => _nodeTorque[node];

  /// <summary>The torque the node's joints carry beyond the sampled share of the loads that declare their reading (<see cref="SetReadingLoad"/>) and sit past them, N*m at the node's own speed, on the joint that carries most with the declared torque added. Equals <see cref="NodeTorque"/> when no such load is carried, and for a joint of a ring.</summary>
  public float NodeResidualTorque(int node) => _nodeResidual[node];

  /// <summary>The declared torque of the loads that declare their reading and sit past the joint chosen for <see cref="NodeResidualTorque"/>, N*m at the node's own speed. Zero when none is carried.</summary>
  public float NodeDeclaredTorque(int node) => _nodeDeclared[node];

  /// <summary>How far the node's joints load it after the last <see cref="SolveTorquePath"/>: the highest torque over rating among them, each joint's torque taken at the node's own speed. Zero for an unrated node.</summary>
  public float NodeLoad(int node) => _nodeLoad[node];

  /// <summary>How far joint <paramref name="edge"/> loads its weakest end after the last <see cref="SolveTorquePath"/>: the higher of its two ends' torque over rating, each end's torque taken at that end's own speed, so a geared end overloads at its own speed. Unrated ends do not count; above 1 the joint is past its rating.</summary>
  public float EdgeLoad(int edge) {
    var (a, b, _, _, _) = _edges[edge];
    return MathF.Max(EndLoad(edge, a), EndLoad(edge, b));
  }

  private float EndLoad(int edge, int node) {
    var (a, _, _, _, _) = _edges[edge];
    var ends = _ends[edge];
    float own = node == a ? ends.RatingA : ends.RatingB;
    float rating = own >= 0f ? own : _rating[node];
    return rating <= 0f || _ratio[node] == 0f
      ? 0f
      : MathF.Abs(_edgeTorque[edge] / _ratio[node]) / rating;
  }

  /// <summary>The joints of the node after the last <see cref="SolveTorquePath"/>: the face the joint crosses on the node's cell (null for a joint that crosses none), its load as <see cref="EdgeLoad"/> reads the node's end, and its torque at the node's own speed in N*m. Empty before the first solve of the present joints and for a node of ratio 0.</summary>
  public IEnumerable<(BlockFacing? Face, float Load, float TorqueNm)> Joints(
    int node
  ) {
    if (_pathTopology != _topology || _ratio[node] == 0f)
      yield break;
    for (int i = _adjacencyStart[node]; i < _adjacencyStart[node + 1]; i++) {
      int e = _adjacencyEdge[i];
      var ends = _ends[e];
      yield return (
        _edges[e].A == node ? ends.FaceA : ends.FaceB,
        EndLoad(e, node),
        MathF.Abs(_edgeTorque[e] / _ratio[node])
      );
    }
  }

  /// <summary>Works out where the torque of the last <see cref="Step"/> flowed: subtree sums for a run with no ring, <c>K phi = e</c> by stiffness for a ring, both at the group's reference speed.</summary>
  public void SolveTorquePath() {
    if (_pathTopology != _topology)
      BuildPath();
    if (_net.Length < _nodes) {
      Array.Resize(ref _net, _nodes);
      Array.Resize(ref _nodeTorque, _nodes);
      Array.Resize(ref _nodeLoad, _nodes);
      Array.Resize(ref _nodeResidual, _nodes);
      Array.Resize(ref _nodeDeclared, _nodes);
    }
    if (_edgeSampled.Length < _edges.Count) {
      _edgeSampled = new float[_edges.Count];
      _edgeDeclared = new float[_edges.Count];
    }
    Array.Clear(_edgeSampled, 0, _edgeSampled.Length);
    Array.Clear(_edgeDeclared, 0, _edgeDeclared.Length);
    for (int i = 0; i < _nodes; i++)
      _injection[i] = 0d;
    NetTorques();
    Array.Clear(_nodeTorque, 0, _nodes);
    SolveTrees();
    SolveRings();
    for (int e = 0; e < _edges.Count; e++) {
      float t = MathF.Abs(_edgeTorque[e]);
      var (a, b, _, _, _) = _edges[e];
      _nodeTorque[a] = MathF.Max(_nodeTorque[a], t);
      _nodeTorque[b] = MathF.Max(_nodeTorque[b], t);
    }
    Array.Clear(_nodeLoad, 0, _nodes);
    for (int e = 0; e < _edges.Count; e++) {
      var (a, b, _, _, _) = _edges[e];
      _nodeLoad[a] = MathF.Max(_nodeLoad[a], EndLoad(e, a));
      _nodeLoad[b] = MathF.Max(_nodeLoad[b], EndLoad(e, b));
    }
    for (int i = 0; i < _nodes; i++)
      _nodeTorque[i] =
        _ratio[i] == 0f ? 0f : _nodeTorque[i] / MathF.Abs(_ratio[i]);
    CarryReadings();
  }

  // Per node, the joint whose residual plus declared torque is largest; a ring joint carries no declared share.
  private void CarryReadings() {
    Array.Clear(_nodeResidual, 0, _nodes);
    Array.Clear(_nodeDeclared, 0, _nodes);
    for (int e = 0; e < _edges.Count; e++) {
      float residual = MathF.Abs(_edgeTorque[e] - _edgeSampled[e]);
      float declared = MathF.Abs(_edgeDeclared[e]);
      Offer(_edges[e].A, residual, declared);
      Offer(_edges[e].B, residual, declared);
    }
  }

  private void Offer(int node, float residual, float declared) {
    float scale = MathF.Abs(_ratio[node]);
    if (scale == 0f)
      return;
    if (
      (residual + declared) / scale
      > _nodeResidual[node] + _nodeDeclared[node]
    ) {
      _nodeResidual[node] = residual / scale;
      _nodeDeclared[node] = declared / scale;
    }
  }

  private void NetTorques() {
    for (int i = 0; i < _nodes; i++) {
      _sampledInjection[i] = 0d;
      _declaredInjection[i] = 0d;
    }
    if (_stepDt <= 0f) {
      Array.Clear(_net, 0, _nodes);
      return;
    }
    if (_netActive.Length < _groups) {
      _netActive = new float[_groups];
      _netResist = new float[_groups];
    }
    Array.Clear(_netActive, 0, _groups);
    Array.Clear(_netResist, 0, _groups);
    for (int i = 0; i < _nodes; i++) {
      int g = _group[i];
      float n = _ratio[i];
      _netActive[g] += n * Effective(i, g);
      _netResist[g] += MathF.Abs(n) * Opposing(i);
    }
    for (int i = 0; i < _nodes; i++) {
      int g = _group[i];
      float n = _ratio[i];
      float active = _netActive[g];
      float resist = _netResist[g];
      float share =
        resist > 0f ? MathF.Min(1f, MathF.Abs(active) / resist) : 0f;
      float heading = _previous[g] != 0f ? _previous[g] : _speed[g];
      float sign = _rest[g]
        ? MathF.Sign(n) * MathF.Sign(active) * share
        : MathF.Sign(n * heading);
      _net[i] = Effective(i, g) - sign * Opposing(i);
      _injection[i] = n * _net[i];
      if (_declares[i]) {
        _sampledInjection[i] = -n * sign * (_load[i] + _standing[i]);
        _declaredInjection[i] = -n * sign * _declared[i];
      }
    }
  }

  private float Effective(int node, int group) {
    float n = _ratio[node];
    float change = n * (_speed[group] - _previous[group]);
    return _drive[node]
      + _slip[node]
      + (_driveSlope[node] - _loadSlope[node]) * change
      - _inertia[node] * change / _stepDt;
  }

  private float Opposing(int node) =>
    _load[node]
    + _standing[node]
    + (1f - _efficiency[node]) * MathF.Abs(_carried[node]);

  private void SolveTrees() {
    if (_edgeTorque.Length < _edges.Count)
      _edgeTorque = new float[_edges.Count];
    int comps = _component.Length;
    bool changed = false;
    for (int c = 0; c < comps; c++) {
      _rootWeight[c] = -1f;
      _rootBest[c] = c;
    }
    for (int i = 0; i < _nodes; i++) {
      int c = _component[i];
      if (_componentEdges[c] >= _componentNodes[c])
        continue;
      float w = MathF.Abs(_ratio[i] * _drive[i]);
      if (w > _rootWeight[c]) {
        _rootWeight[c] = w;
        _rootBest[c] = i;
      }
    }
    for (int c = 0; c < comps; c++) {
      if (_component[c] != c || _componentEdges[c] >= _componentNodes[c])
        continue;
      if (_roots[c] != _rootBest[c]) {
        _roots[c] = _rootBest[c];
        changed = true;
      }
    }
    if (changed || _orderLength < 0)
      BuildOrder();
    for (int k = _orderLength - 1; k >= 0; k--) {
      int v = _order[k];
      int e = _parentEdge[v];
      if (e < 0)
        continue;
      double sub = _injection[v];
      _injection[_parentNode[v]] += sub;
      _edgeTorque[e] = (float)(_edges[e].B == v ? -sub : sub);
      double sampled = _sampledInjection[v];
      _sampledInjection[_parentNode[v]] += sampled;
      _edgeSampled[e] = (float)(_edges[e].B == v ? -sampled : sampled);
      double declared = _declaredInjection[v];
      _declaredInjection[_parentNode[v]] += declared;
      _edgeDeclared[e] = (float)(_edges[e].B == v ? -declared : declared);
    }
  }

  private void BuildOrder() {
    _orderLength = 0;
    var seen = new bool[_nodes];
    var queue = new int[_nodes];
    for (int c = 0; c < _component.Length; c++) {
      if (_component[c] != c || _componentEdges[c] >= _componentNodes[c])
        continue;
      int head = _orderLength;
      queue[_orderLength++] = _roots[c];
      seen[_roots[c]] = true;
      _parentEdge[_roots[c]] = -1;
      _parentNode[_roots[c]] = -1;
      for (; head < _orderLength; head++) {
        int v = queue[head];
        for (int s = _adjacencyStart[v]; s < _adjacencyStart[v + 1]; s++) {
          int e = _adjacencyEdge[s];
          int u = _edges[e].A == v ? _edges[e].B : _edges[e].A;
          if (seen[u])
            continue;
          seen[u] = true;
          _parentEdge[u] = e;
          _parentNode[u] = v;
          queue[_orderLength++] = u;
        }
      }
    }
    Array.Copy(queue, _order, _orderLength);
  }

  private void SolveRings() {
    if (_loopEdge.Length == 0)
      return;
    var sums = new double[_nodes];
    var counts = new int[_nodes];
    for (int i = 0; i < _nodes; i++) {
      sums[_component[i]] += _injection[i];
      counts[_component[i]]++;
    }
    _solver.Begin();
    var diagonal = new double[_nodes];
    for (int e = 0; e < _loopEdge.Length; e++) {
      var (a, b, _, _, stiffness) = _edges[_loopEdge[e]];
      double k = stiffness * MathF.Abs(_ratio[a] * _ratio[b]);
      diagonal[a] += k;
      diagonal[b] += k;
      _solver.AddEdge(e, -k, -k);
    }
    for (int i = 0; i < _nodes; i++) {
      bool ring =
        _componentEdges[_component[i]] >= _componentNodes[_component[i]];
      if (!ring) {
        _solver.AddDiagonal(i, 1d);
        _angle[i] = 0d;
        continue;
      }
      _solver.AddDiagonal(i, diagonal[i]);
      _angle[i] = _injection[i] - sums[_component[i]] / counts[_component[i]];
    }
    foreach (int g in _loopGround)
      _solver.AddDiagonal(g, 1e-9d * diagonal[g]);
    _solver.Solve(_angle);
    for (int e = 0; e < _loopEdge.Length; e++) {
      var (a, b, _, _, stiffness) = _edges[_loopEdge[e]];
      double k = stiffness * MathF.Abs(_ratio[a] * _ratio[b]);
      _edgeTorque[_loopEdge[e]] = (float)(k * (_angle[a] - _angle[b]));
    }
  }

  private void BuildPath() {
    _pathTopology = _topology;
    int n = _nodes;
    int m = _edges.Count;
    _component = new int[n];
    for (int i = 0; i < n; i++)
      _component[i] = i;
    int Find(int x) {
      while (_component[x] != x)
        x = _component[x] = _component[_component[x]];
      return x;
    }
    for (int e = 0; e < m; e++) {
      int a = Find(_edges[e].A);
      int b = Find(_edges[e].B);
      if (a != b)
        _component[Math.Max(a, b)] = Math.Min(a, b);
    }
    for (int i = 0; i < n; i++)
      _component[i] = Find(i);
    _componentNodes = new int[n];
    _componentEdges = new int[n];
    for (int i = 0; i < n; i++)
      _componentNodes[_component[i]]++;
    for (int e = 0; e < m; e++)
      _componentEdges[_component[_edges[e].A]]++;

    _adjacencyStart = new int[n + 1];
    for (int e = 0; e < m; e++) {
      _adjacencyStart[_edges[e].A + 1]++;
      _adjacencyStart[_edges[e].B + 1]++;
    }
    for (int i = 0; i < n; i++)
      _adjacencyStart[i + 1] += _adjacencyStart[i];
    _adjacencyEdge = new int[2 * m];
    var fill = (int[])_adjacencyStart.Clone();
    for (int e = 0; e < m; e++) {
      _adjacencyEdge[fill[_edges[e].A]++] = e;
      _adjacencyEdge[fill[_edges[e].B]++] = e;
    }

    var loops = new System.Collections.Generic.List<int>();
    for (int e = 0; e < m; e++) {
      int c = _component[_edges[e].A];
      if (_componentEdges[c] >= _componentNodes[c])
        loops.Add(e);
    }
    _loopEdge = [.. loops];
    _loopFrom = new int[_loopEdge.Length];
    _loopTo = new int[_loopEdge.Length];
    for (int e = 0; e < _loopEdge.Length; e++) {
      _loopFrom[e] = _edges[_loopEdge[e]].A;
      _loopTo[e] = _edges[_loopEdge[e]].B;
    }
    var grounds = new System.Collections.Generic.List<int>();
    for (int c = 0; c < n; c++)
      if (_component[c] == c && _componentEdges[c] >= _componentNodes[c])
        grounds.Add(c);
    _loopGround = [.. grounds];
    if (_loopEdge.Length > 0)
      _solver.SetTopology(n, _loopFrom, _loopTo, _loopEdge.Length);

    _roots = new int[n];
    _rootWeight = new float[n];
    _rootBest = new int[n];
    Array.Fill(_roots, -1);
    _order = new int[n];
    _parentEdge = new int[n];
    _parentNode = new int[n];
    _orderLength = -1;
    _injection = new double[n];
    _sampledInjection = new double[n];
    _declaredInjection = new double[n];
    _angle = new double[n];
    _edgeTorque = new float[m];
  }
}
