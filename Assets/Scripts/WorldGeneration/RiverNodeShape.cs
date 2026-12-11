/*
Shape settings of the rivers at a node of a path: the shapes of the biomes of the 4 chunk centers around it, weighted bilinearly, so the shape eases across biome
borders (see WorldGenerator.BlendRiverShapes). widthByErosion is already evaluated, since each biome has its own spline
*/
public struct RiverNodeShape{
	public float widthMin;
	public float widthMax;
	public float widthMultiplier;
	public float widthStep;
	public float widthGrowth;
	public float depthMin;
	public float depthMax;
	public float depthNoise;
	public float bankSlope;
	public float bankCurve;
	public float bankHeightMin;
	public float bankHeightMax;
	public float levelShore;
	public float bedFlatness;
	public float fillSlope;
	public float shoreWander;
	public float fallHeight;
	public float fallSlope;
	public float valleyWidth;
}
