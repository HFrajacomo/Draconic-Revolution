/*
Client only. The shared tables and shader globals every chunk build reads. They are only built once and live until the application quits
(see BlockEncyclopediaECS.Destroy), so whoever builds chunks first (a menu or the game) pays for them
*/
public static class ChunkBuildResources{
	// Must be called after the VoxelLoader finished, before any chunk is built
	public static void Prepare(){
		BlockEncyclopediaECS.InitializeNativeStructures();
		VoxelLoader.InitBlockEncyclopediaECS();
		ObjectMeshTables.Build();
		AnimatedObjectTables.Build();
		GroundCoverMesh.Build();
		ShaderLoader.BindDamageDecals();
		ChunkMeshLayout.Init();
	}
}
