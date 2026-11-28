using Urbanova.Application.Analysis;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.ValueObjects;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>
/// Service port for grouping related thermal findings into spatial clusters (AE FR 008, AE TC 013, AE TC 014).
/// Reconciles documented DBSCAN vs implemented Union-Find discrepancy by establishing
/// 'Adjacency-UnionFind-v1' as the authoritative, deterministic grouping methodology.
/// </summary>
public interface IThermalZoneGroupingService
{
    IReadOnlyList<ThermalZoneDto> GroupThermalZones(
        IReadOnlyList<AreaValue> values,
        NormalizedGeometry geometry,
        string? requestedMethod = null);
}

/// <summary>
/// Deterministic Disjoint-Set / Union-Find spatial adjacency clustering implementation.
/// </summary>
public sealed class ThermalZoneGroupingService : IThermalZoneGroupingService
{
    public const string ApprovedMethod = "Adjacency-UnionFind-v1";

    public IReadOnlyList<ThermalZoneDto> GroupThermalZones(
        IReadOnlyList<AreaValue> values,
        NormalizedGeometry geometry,
        string? requestedMethod = null)
    {
        // AE TC 013: Detect clustering method discrepancy
        if (!string.IsNullOrWhiteSpace(requestedMethod))
        {
            var normalized = requestedMethod.Trim();
            if (!normalized.Equals(ApprovedMethod, StringComparison.OrdinalIgnoreCase) &&
                !normalized.Equals("UnionFind", StringComparison.OrdinalIgnoreCase))
            {
                throw AnalysisException.UnapprovedClusteringMethod(requestedMethod);
            }
        }

        if (values.Count == 0 || geometry.Polygons.Count == 0)
            return [];

        int n = Math.Min(values.Count, geometry.Polygons.Count);
        var uf = new DisjointSet(n);

        // Precompute bounding boxes and validity for each polygon
        var boxes = new BoundingBox[n];
        var isSufficient = new bool[n];

        for (int i = 0; i < n; i++)
        {
            var poly = geometry.Polygons[i];
            boxes[i] = ComputeBoundingBox(poly);
            // AE TC 014: Check for sufficient/valid spatial geometry
            isSufficient[i] = poly.Area > 0 && poly.Rings.Count > 0 && poly.Rings[0].Count >= 3;
        }

        // Pairwise adjacency check for polygons with matching classification
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                // Only cluster polygons of the same thermal classification
                if (values[i].Classification != values[j].Classification)
                    continue;

                if (!isSufficient[i] || !isSufficient[j])
                    continue;

                if (AreAdjacent(geometry.Polygons[i], geometry.Polygons[j], boxes[i], boxes[j]))
                {
                    uf.Union(i, j);
                }
            }
        }

        // Aggregate grouped zones
        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            int root = uf.Find(i);
            if (!groups.TryGetValue(root, out var list))
            {
                list = [];
                groups[root] = list;
            }
            list.Add(i);
        }

        var result = new List<ThermalZoneDto>();
        int zoneId = 1;

        foreach (var (_, indices) in groups.OrderBy(kvp => kvp.Value.Min()))
        {
            double totalArea = 0.0;
            double weightedTempSum = 0.0;
            bool hasInsufficientData = false;

            foreach (var idx in indices)
            {
                var val = values[idx];
                totalArea += val.Area;
                weightedTempSum += val.Value * val.Area;

                if (!isSufficient[idx])
                {
                    hasInsufficientData = true;
                }
            }

            double meanTemp = totalArea > 0
                ? Math.Round(weightedTempSum / totalArea, 2)
                : Math.Round(indices.Average(idx => values[idx].Value), 2);

            var classification = values[indices[0]].Classification.ToString();

            // AE TC 014: Mark as Limited if spatial data was insufficient/degenerate
            string status = hasInsufficientData ? "Limited" : "Complete";
            string? limitationReason = hasInsufficientData
                ? "One or more polygons in zone contain degenerate geometry or zero area; zone boundary approximation is limited."
                : null;

            result.Add(new ThermalZoneDto(
                ZoneId: zoneId++,
                PolygonIndices: indices,
                MeanTemperature: meanTemp,
                TotalArea: Math.Round(totalArea, 4),
                Classification: classification,
                GroupingMethod: ApprovedMethod,
                Status: status,
                LimitationReason: limitationReason));
        }

        return result;
    }

    private static bool AreAdjacent(
        NormalizedPolygon p1, NormalizedPolygon p2,
        BoundingBox b1, BoundingBox b2)
    {
        // Bounding box proximity check (with 1e-4 tolerance for floating point boundary adjacency)
        const double tolerance = 1e-4;
        if (b1.MaxX + tolerance < b2.MinX || b2.MaxX + tolerance < b1.MinX ||
            b1.MaxY + tolerance < b2.MinY || b2.MaxY + tolerance < b1.MinY)
        {
            return false;
        }

        // Check if any vertices touch or share points within tolerance
        var pts1 = p1.Rings.SelectMany(r => r).ToList();
        var pts2 = p2.Rings.SelectMany(r => r).ToList();

        foreach (var pt1 in pts1)
        {
            foreach (var pt2 in pts2)
            {
                double dx = pt1.X - pt2.X;
                double dy = pt1.Y - pt2.Y;
                if ((dx * dx + dy * dy) <= (tolerance * tolerance))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static BoundingBox ComputeBoundingBox(NormalizedPolygon poly)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;

        foreach (var ring in poly.Rings)
        {
            foreach (var pt in ring)
            {
                if (pt.X < minX) minX = pt.X;
                if (pt.X > maxX) maxX = pt.X;
                if (pt.Y < minY) minY = pt.Y;
                if (pt.Y > maxY) maxY = pt.Y;
            }
        }

        return new BoundingBox(minX, minY, maxX, maxY);
    }

    private sealed record BoundingBox(double MinX, double MinY, double MaxX, double MaxY);

    private sealed class DisjointSet
    {
        private readonly int[] _parent;
        private readonly int[] _rank;

        public DisjointSet(int size)
        {
            _parent = new int[size];
            _rank = new int[size];
            for (int i = 0; i < size; i++)
                _parent[i] = i;
        }

        public int Find(int i)
        {
            if (_parent[i] == i)
                return i;
            return _parent[i] = Find(_parent[i]);
        }

        public void Union(int i, int j)
        {
            int rootI = Find(i);
            int rootJ = Find(j);
            if (rootI == rootJ) return;

            if (_rank[rootI] < _rank[rootJ])
            {
                _parent[rootI] = rootJ;
            }
            else if (_rank[rootI] > _rank[rootJ])
            {
                _parent[rootJ] = rootI;
            }
            else
            {
                _parent[rootJ] = rootI;
                _rank[rootI]++;
            }
        }
    }
}
