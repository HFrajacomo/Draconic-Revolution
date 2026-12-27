using UnityEngine;

/*
Client only. The path of one wind streak and the part of it that is visible (see WindStreakRenderer)
	The path never changes after it's shaped: the wind's direction, bent by a slow wave and maybe one loop. It's stored as points at the same
	distance from each other, so a distance along the path turns into a position with one interpolation
	The visible part is a window that moves along the path: the head draws the line and the tail erases it
*/
public class WindStreak{
	// Points of the path, relative to its middle until Place
	private Vector3[] path = new Vector3[PATH_POINTS];
	private float length;
	private float visibleLength;
	private float speed;
	// Distance of the head along the path. Goes past the end, until the tail gets there
	private float head;

	// Voxel Light of the path, normalized
	public float natural = 1f;
	public float extra = 0f;

	public static readonly int PATH_POINTS = 97;
	// The path turns the most in the middle of a loop, by this much more than a circle of the same length would
	private static readonly float LOOP_LENGTH_FACTOR = 1.5f;
	// The wave sideways, compared to the one up and down
	private static readonly float SIDE_WAVE = 0.6f;
	private static readonly float SIDE_WAVE_LENGTH = 1.37f;
	// Loops stand upright, leaning up to this many degrees to a side
	private static readonly float MAX_LOOP_LEAN = 40f;
	// Where a loop may start, as a share of the path
	private static readonly float MIN_LOOP_START = 0.2f;
	private static readonly float MAX_LOOP_START = 0.5f;


	/*
	Gives the streak a new path around (0,0,0), toward direction (horizontal and normalized). strength (0 to 1) makes it faster and longer
		The path is followed step by step from the angle it has at each distance, so it's smooth and its points are equally spaced
	*/
	public void Shape(Vector3 direction, float strength, float loopChance, WindStreakShapeSettings shape, WindStreakLookSettings look){
		Vector3 side = new Vector3(direction.z, 0f, -direction.x);
		Vector3 position = Vector3.zero;
		Vector3 forward, up, middle;
		float slope = 2f * Mathf.PI * shape.waveHeight / shape.waveLength;
		float phase = Random.Range(0f, 2f * Mathf.PI);
		float sidePhase = Random.Range(0f, 2f * Mathf.PI);
		float waveScale = Random.Range(0.5f, 1f);
		float lean = Random.Range(-MAX_LOOP_LEAN, MAX_LOOP_LEAN) * Mathf.Deg2Rad;
		float loopLength = 0f;
		float loopStart = 0f;
		float step, distance, pitch, yaw;

		this.length = Random.Range(shape.minPathLength, shape.maxPathLength);

		if(Random.value < loopChance){
			loopLength = 2f * Mathf.PI * Random.Range(shape.minLoopRadius, shape.maxLoopRadius) * LOOP_LENGTH_FACTOR;
			loopStart = this.length * Random.Range(MIN_LOOP_START, MAX_LOOP_START);
			this.length += loopLength;
		}

		step = this.length / (PATH_POINTS - 1);
		up = Vector3.up * Mathf.Cos(lean) + side * Mathf.Sin(lean);

		for(int i=0; i < PATH_POINTS; i++){
			this.path[i] = position;

			// Angles halfway to the next point
			distance = (i + 0.5f) * step;
			pitch = slope * waveScale * Mathf.Sin(2f * Mathf.PI * distance / shape.waveLength + phase);
			yaw = slope * waveScale * SIDE_WAVE * Mathf.Sin(2f * Mathf.PI * distance / (shape.waveLength * SIDE_WAVE_LENGTH) + sidePhase);

			if(loopLength > 0f)
				pitch += 2f * Mathf.PI * SmoothStep((distance - loopStart) / loopLength);

			forward = direction * Mathf.Cos(yaw) + side * Mathf.Sin(yaw);
			position += (forward * Mathf.Cos(pitch) + up * Mathf.Sin(pitch)) * step;
		}

		middle = this.path[PATH_POINTS / 2];

		for(int i=0; i < PATH_POINTS; i++)
			this.path[i] -= middle;

		this.visibleLength = Mathf.Lerp(shape.minVisibleLength, shape.maxVisibleLength, strength) * Random.Range(0.8f, 1.2f);
		this.speed = Mathf.Lerp(look.minSpeed, look.maxSpeed, strength) * Random.Range(0.85f, 1.15f);
		this.head = 0f;
	}

	// Moves the whole path, to its place or with the world's origin
	public void Move(Vector3 delta){
		for(int i=0; i < PATH_POINTS; i++)
			this.path[i] += delta;
	}

	public Vector3 GetPathPoint(int i){return this.path[i];}
	public float GetLength(){return this.length;}
	public float GetHead(){return this.head;}
	public float GetVisibleLength(){return this.visibleLength;}

	// False once the tail got to the end of the path
	public bool Tick(float deltaTime){
		this.head += this.speed * deltaTime;

		return this.head - this.visibleLength < this.length;
	}

	// Position at a distance along the path
	public Vector3 GetPosition(float distance){
		float point = Mathf.Clamp01(distance / this.length) * (PATH_POINTS - 1);
		int i = Mathf.Min((int)point, PATH_POINTS - 2);

		return Vector3.LerpUnclamped(this.path[i], this.path[i+1], point - i);
	}

	public static float SmoothStep(float t){
		t = Mathf.Clamp01(t);

		return t * t * (3f - 2f * t);
	}
}
