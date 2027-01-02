using UnityEngine;

public class DepletableAttribute{
	private ushort current;
	private ushort maximum;
	private bool CAN_GO_BELOW_ZERO = false;

	public DepletableAttribute(ushort max){
		this.current = max;
		this.maximum = max;
	}

	public DepletableAttribute(ushort cur, ushort max){
		this.current = cur;
		this.maximum = max;	
	}

	public DepletableAttribute(ushort cur, ushort max, bool belowZero){
		this.current = cur;
		this.maximum = max;	
		this.CAN_GO_BELOW_ZERO = belowZero;
	}

	// Returns true if is Maxed
	public bool Add(ushort amount){
		this.current = (ushort)Mathf.Min(this.current + amount, this.maximum);

		return this.current == this.maximum;
	}

	// Returns true if is zeroed. Stops at 0: a bigger amount doesn't wrap around
	public bool Subtract(ushort amount){
		if(amount >= this.current)
			this.current = 0;
		else
			this.current = (ushort)(this.current - amount);

		return this.current == 0 && !CAN_GO_BELOW_ZERO;
	}

	// Changes the maximum. What a higher one adds is also gained, unless the bar is at 0: a dead player doesn't come back
	public void SetMaximum(ushort max){
		if(max > this.maximum && this.current > 0)
			this.current = (ushort)(this.current + max - this.maximum);

		this.maximum = max;
		this.current = (ushort)Mathf.Min(this.current, max);
	}

	// Sets the DepletableAttribute to go below zero (especially useful for Rage mode, where your HP can go below zero)
	public void SetBelowZeroFlag(bool value){
		this.CAN_GO_BELOW_ZERO = value;
	}

	// Fraction of the maximum left. 0 for bars with a maximum of 0
	public float GetFloat(){
		if(this.maximum == 0)
			return 0f;

		return (float)this.current/this.maximum;
	}

	public ushort GetCurrentValue(){return this.current;}
	public ushort GetMaximumValue(){return this.maximum;}
	public bool GetZeroFlag(){return this.CAN_GO_BELOW_ZERO;}

	public override string ToString(){
		return current + "/" + maximum;
	}
}