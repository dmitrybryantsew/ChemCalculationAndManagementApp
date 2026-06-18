using ChemCalculationAndManagementApp.RpSystem;

namespace ChemCalculationAndManagementApp.Services;

public static class RpMovementCostService
{
    public const int CostScale = 10;

    public static bool TryGetStepCost(World world, Vec3Int origin, Vec3Int destination, RpMovementMode mode, out int cost)
    {
        cost = CostScale;
        if (!world.Tiles.TryGetValue(origin, out var originTile) ||
            originTile.Solidity == TileSolidity.Solid ||
            !world.Tiles.TryGetValue(destination, out var destinationTile) ||
            destinationTile.Solidity == TileSolidity.Solid)
        {
            return false;
        }

        if (!RpSimulationService.CanEnter(world, origin, destination))
        {
            return false;
        }

        if (IsLiquid(destinationTile))
        {
            if (mode == RpMovementMode.Swim)
            {
                cost = CostScale;
                return true;
            }

            return false;
        }

        cost = mode == RpMovementMode.Fly ? 12 : CostScale;
        return mode is RpMovementMode.Walk or RpMovementMode.Fly or RpMovementMode.Climb;
    }

    public static bool IsTeleportDestination(Tile tile)
        => tile.Solidity != TileSolidity.Solid && !IsHazard(tile);

    public static int Heuristic(Vec3Int a, Vec3Int b)
        => (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z)) * CostScale;

    public static bool IsLiquid(Tile tile)
        => tile.FluidLevel > 0 ||
            tile.BulkState == MaterialState.Liquid ||
            tile.BulkMaterial is MaterialType.Water or MaterialType.Blood or MaterialType.Oil or MaterialType.SapLiquid or MaterialType.Lava;

    public static bool IsHazard(Tile tile)
        => tile.BulkMaterial is MaterialType.Fire or MaterialType.Lava ||
            tile.BulkState == MaterialState.Plasma;
}
