using UnityEngine;

/*
Server only. The point of a convex volume closest to an origin, found exactly. Attack deliveries use it to test a target's whole
hitbox against their volume: the target is inside when its hitbox, cut by the delivery's half-spaces, isn't empty, and the point
returned is the part of it nearest the attacker (the hit point). A delivery never tests a single point of the hitbox
	Usage: Begin(origin), SetHitbox(entity), AddHalfSpace for each plane of the delivery's volume, then TryFind
	A half-space keeps the points on the side of its plane opposite to its normal. SetHitbox bounds the volume, which must be bounded
	How: if the origin is inside every half-space, it is the answer. Otherwise the answer lies on a face of the volume: each plane's
	face is a quad on it, big enough to cover the hitbox, clipped by every other half-space (Sutherland-Hodgman). The nearest point
	of the faces is the answer. When no face is left, the volume is empty
	Everything is kept relative to the origin, so large world coordinates don't cost precision
	Static buffers, no allocations: main thread only
*/
public static class ConvexClosestPoint{
	public static readonly int MAX_PLANES = 16;
	// Each clip adds at most one vertex to the quad
	private static readonly int MAX_VERTICES = MAX_PLANES + 4;
	// Half-width of a face's quad, in bounds radii. The volume is within one radius of the bounds center, and so is its projection
	private static readonly float QUAD_SCALE = 2.5f;
	// Blocks. Points this close to a plane count as on its kept side, so faces on coinciding planes aren't clipped away by rounding
	private static readonly float CLIP_EPSILON = 1e-5f;
	private static readonly float MIN_BOUNDS_RADIUS = 0.01f;

	private static Vector3 origin;
	private static Vector3[] normals = new Vector3[MAX_PLANES];
	// Relative to the origin: a plane keeps the points p (relative) with dot(normal, p) <= offset
	private static float[] offsets = new float[MAX_PLANES];
	private static int planeCount;
	private static Vector3 boundsCenter;
	private static float boundsRadius;
	private static Vector3[] polygon = new Vector3[MAX_VERTICES];
	private static Vector3[] clipped = new Vector3[MAX_VERTICES];


	// Starts a new volume. origin (absolute) is the point the closest one is searched for, usually the attacker's eyes
	public static void Begin(Vector3 from){
		origin = from;
		planeCount = 0;
		boundsCenter = Vector3.zero;
		boundsRadius = MIN_BOUNDS_RADIUS;
	}

	// The 6 planes of an entity's hitbox (from its feet up, EntityDefinition.hitbox). They also bound the volume
	public static void SetHitbox(AbstractAI entity){
		Vector3 feet = entity.position - origin;
		Vector3 size = entity.definition.hitbox;
		Vector3 min = new Vector3(feet.x - size.x * 0.5f, feet.y, feet.z - size.z * 0.5f);
		Vector3 max = new Vector3(feet.x + size.x * 0.5f, feet.y + size.y, feet.z + size.z * 0.5f);

		AddRelative(Vector3.right, max.x);
		AddRelative(Vector3.left, -min.x);
		AddRelative(Vector3.up, max.y);
		AddRelative(Vector3.down, -min.y);
		AddRelative(Vector3.forward, max.z);
		AddRelative(Vector3.back, -min.z);

		boundsCenter = (min + max) * 0.5f;
		boundsRadius = Mathf.Max(size.magnitude * 0.5f, MIN_BOUNDS_RADIUS);
	}

	// Keeps the side of the plane through pointOnPlane (absolute) opposite to normal. normal doesn't need to be unit length
	public static void AddHalfSpace(Vector3 normal, Vector3 pointOnPlane){
		float length = normal.magnitude;

		if(length < 1e-8f)
			return;

		normal /= length;
		AddRelative(normal, Vector3.Dot(normal, pointOnPlane - origin));
	}

	// For volumes made of alternatives (a union): the planes added so far, to go back to with SetPlaneCount
	public static int GetPlaneCount(){return planeCount;}

	// Drops the planes added after the first count
	public static void SetPlaneCount(int count){
		planeCount = Mathf.Clamp(count, 0, planeCount);
	}

	// The point of the volume closest to the origin (absolute). False when the volume is empty
	public static bool TryFind(out Vector3 point){
		float bestSqr = float.PositiveInfinity;
		float sqr;
		Vector3 candidate;
		Vector3[] face;
		int count;

		point = origin;

		if(Contains(Vector3.zero))
			return true;

		for(int i=0; i < planeCount; i++){
			count = BuildFace(i, out face);

			if(count == 0)
				continue;

			candidate = ClosestOnPolygon(face, count, normals[i]);
			sqr = candidate.sqrMagnitude;

			if(sqr < bestSqr){
				bestSqr = sqr;
				point = origin + candidate;
			}
		}

		return bestSqr < float.PositiveInfinity;
	}

	private static void AddRelative(Vector3 normal, float offset){
		if(planeCount >= MAX_PLANES){
			Debug.LogError($"[ConvexClosestPoint] More than {MAX_PLANES} planes: the extra ones are ignored");
			return;
		}

		normals[planeCount] = normal;
		offsets[planeCount] = offset;
		planeCount++;
	}

	// Whether a point (relative) is inside every half-space
	private static bool Contains(Vector3 p){
		for(int i=0; i < planeCount; i++){
			if(Vector3.Dot(normals[i], p) > offsets[i] + CLIP_EPSILON)
				return false;
		}

		return true;
	}

	/*
	The face of the volume on plane i: a quad on the plane around the bounds center, clipped by every other half-space
		Its vertices are counter-clockwise seen from the side the normal points to. Returns how many there are (0: no face)
	*/
	private static int BuildFace(int plane, out Vector3[] face){
		Vector3 n = normals[plane];
		Vector3 center = boundsCenter - n * (Vector3.Dot(n, boundsCenter) - offsets[plane]);
		Vector3 tangent = Mathf.Abs(n.x) < 0.9f ? Vector3.right : Vector3.up;
		Vector3 u = Vector3.Cross(n, tangent).normalized * (boundsRadius * QUAD_SCALE);
		Vector3 v = Vector3.Cross(n, u);
		Vector3[] input = polygon;
		Vector3[] output = clipped;
		Vector3[] swap;
		int count = 4;

		input[0] = center + u;
		input[1] = center + v;
		input[2] = center - u;
		input[3] = center - v;

		for(int i=0; i < planeCount && count > 0; i++){
			if(i == plane)
				continue;

			count = Clip(input, count, output, normals[i], offsets[i]);
			swap = input;
			input = output;
			output = swap;
		}

		face = input;
		return count;
	}

	// Sutherland-Hodgman: the part of a convex polygon on the kept side of a plane. Keeps the winding
	private static int Clip(Vector3[] input, int count, Vector3[] output, Vector3 n, float offset){
		int written = 0;
		Vector3 a, b;
		float da, db;
		bool insideA, insideB;

		for(int i=0; i < count; i++){
			a = input[i];
			b = input[(i + 1) % count];
			da = Vector3.Dot(n, a) - offset;
			db = Vector3.Dot(n, b) - offset;
			insideA = da <= CLIP_EPSILON;
			insideB = db <= CLIP_EPSILON;

			if(insideA)
				output[written++] = a;
			if(insideA != insideB)
				output[written++] = a + (b - a) * (da / (da - db));
		}

		return written;
	}

	// The point of a convex polygon (relative, counter-clockwise about n) closest to the origin
	private static Vector3 ClosestOnPolygon(Vector3[] face, int count, Vector3 n){
		Vector3 projected = n * Vector3.Dot(face[0], n);
		Vector3 best, candidate, a, b;
		bool inside = count >= 3;

		for(int i=0; inside && i < count; i++){
			a = face[i];
			b = face[(i + 1) % count];

			if(Vector3.Dot(Vector3.Cross(b - a, projected - a), n) < -CLIP_EPSILON)
				inside = false;
		}

		if(inside)
			return projected;

		best = face[0];

		for(int i=0; i < count; i++){
			candidate = ClosestOnSegment(face[i], face[(i + 1) % count]);

			if(candidate.sqrMagnitude < best.sqrMagnitude)
				best = candidate;
		}

		return best;
	}

	// The point of the segment a-b (relative) closest to the origin
	private static Vector3 ClosestOnSegment(Vector3 a, Vector3 b){
		Vector3 ab = b - a;
		float lengthSqr = ab.sqrMagnitude;
		float t;

		if(lengthSqr < 1e-12f)
			return a;

		t = Mathf.Clamp01(-Vector3.Dot(a, ab) / lengthSqr);
		return a + ab * t;
	}
}
