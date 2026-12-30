using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class TimeOfDay : MonoBehaviour
{
    [System.NonSerialized]
    public Server server;
    [System.NonSerialized]
    public Client client;
    public static readonly byte tickRate = 40;
    public static readonly float timeRate = 1f/TimeOfDay.tickRate;
    public static readonly byte ticksForMinute = (byte)(TimeOfDay.tickRate * 2); // two seconds worth of ticks
    public static readonly int ticksForHours = ticksForMinute*60;
    public static readonly int ticksForDays = ticksForHours*24;

    // Hour of day 0 in which new worlds start
    public static readonly byte START_HOUR = 6;

    // Continuous client clock (see GetWorldMinutes)
    public static readonly int MINUTES_FOR_DAY = 1440;
    public static readonly double MINUTE_SECONDS = (double)TimeOfDay.ticksForMinute / TimeOfDay.tickRate;
    private static readonly double CLOCK_CORRECTION_GAIN = 0.5;
    private static readonly double CLOCK_MIN_RATE = 0.5;
    private static readonly double CLOCK_MAX_RATE = 1.5;
    private static readonly double CLOCK_SNAP_MINUTES = 5.0;

    private float faketicks = 0f;

    // Server only: real time not simulated by the entity tick yet. Entities tick at exactly tickRate, catching up at most MAX_ENTITY_CATCHUP_TICKS per frame
    private float entityTickAccumulator = 0f;
    private static readonly int MAX_ENTITY_CATCHUP_TICKS = 4;
    // Server only: time simulated by the entity tick, in milliseconds. See GetEntityTimestamp
    private double entityClock = 0.0;

    /*
    Client only: absolute in-game time in minutes, fraction included. It never steps or runs backwards, so anything animated from it (wind, clouds) stays smooth.
    Server time syncs only steer its rate: syncedMinutes is the last synced time and secondsSinceSync estimates how far the server is past it
    */
    private double worldMinutes = 0.0;
    private double syncedMinutes = 0.0;
    private double secondsSinceSync = 0.0;
    private bool hasClockSync = false;

    // Client only: raised when a server time sync makes the clock snap (a time command), so time-driven effects update at once
    public event Action onTimeJump;

    /*
    Server only: sum of every clock jump (SetTime), in ticks. The clock is what players see (hours, minutes), while the simulation time
    (clock - clockShiftTicks) never jumps: Block Updates and the age of unloaded chunks run on it, so a time command never fast-forwards
    or rewinds them. Saved in the World Data File
    */
    private long clockShiftTicks = 0;
	public float ticks = 0f;
	public byte minutes = 0;
	public byte hours = START_HOUR;
	public uint days = 0;
    private byte[] timeArray = new byte[7];
    public bool LOCKTIME = true;
    public bool isClient;

    private GameObject player;

    private bool SENDTIMEFLAG = false;

    // Position properties
    private NetMessage movementMessage;
    private Vector3 position;
    private Vector3 rotation;
    private ChunkPos currentPos;
    private ChunkPos lastPos;
    private CastCoord cacheCoord;

    void Update()
    {
        if(!this.LOCKTIME && !isClient){

            // If there are no players in the server, don't run
            if(this.server.connections.Count == 0)
                return;

            ticks += Time.deltaTime * TimeOfDay.tickRate;
            this.entityTickAccumulator += Time.deltaTime;

            if(ticks >= TimeOfDay.ticksForMinute){
            	ticks = 0f;
            	minutes++;
                this.SENDTIMEFLAG = true;
            }

            if(minutes >= 60){
            	minutes = 0;
            	hours++;
            }

            if(hours >= 24){
            	hours = 0;
            	days++;
            }

            // If server, sends time update to client
            if(this.SENDTIMEFLAG && !this.isClient){
                NetMessage message = new NetMessage(NetCode.SENDGAMETIME);
                message.SendGameTime(this.days, this.hours, this.minutes);
                this.server.SendAll(message.GetMessage(), message.size);

                this.SENDTIMEFLAG = false;
            }

            RunEntityTicks();

        }
        else if(isClient){
            faketicks += Time.deltaTime * TimeOfDay.ticksForMinute;

            if(faketicks >= TimeOfDay.ticksForMinute){
                faketicks = 0f;
            }

            AdvanceWorldClock(Time.deltaTime);
        }
    }

    /*
    Moves the continuous client clock forward. It runs at real speed and follows the server with a soft correction of its rate:
    it catches up or slows down (never below CLOCK_MIN_RATE, so it never stops or goes back) instead of stepping to the synced time
    */
    private void AdvanceWorldClock(float deltaTime){
        if(!this.hasClockSync){
            this.worldMinutes = GetSyncedMinutes() + this.faketicks / TimeOfDay.ticksForMinute;
            return;
        }

        this.secondsSinceSync += deltaTime;

        double error = (this.syncedMinutes + this.secondsSinceSync / MINUTE_SECONDS) - this.worldMinutes;
        double rate = Math.Clamp(1.0 + error * CLOCK_CORRECTION_GAIN, CLOCK_MIN_RATE, CLOCK_MAX_RATE);

        this.worldMinutes += deltaTime / MINUTE_SECONDS * rate;
    }

    // Takes a server time sync into the continuous clock. Only a big difference (joining a world, a time command) makes it snap
    private void SyncWorldClock(){
        bool jumped = this.hasClockSync && Math.Abs(GetSyncedMinutes() - this.worldMinutes) > CLOCK_SNAP_MINUTES;

        this.syncedMinutes = GetSyncedMinutes();
        this.secondsSinceSync = 0.0;

        if(!this.hasClockSync || jumped){
            this.worldMinutes = this.syncedMinutes;
            this.hasClockSync = true;
        }

        if(jumped && this.onTimeJump != null)
            this.onTimeJump();
    }

    private double GetSyncedMinutes(){
        return (double)this.days * MINUTES_FOR_DAY + this.hours * 60 + this.minutes;
    }

    // Client only: absolute in-game minutes since day 0, as a smooth and always increasing value. Use it to animate anything that must never jump
    public double GetWorldMinutes(){
        return this.worldMinutes;
    }

    public void SetLock(bool flag){
        this.LOCKTIME = flag;
    }

    public void SetServer(Server sv){
        this.server = sv;
    }

    public void SetClient(Client cli){
        this.client = cli;
    }

    public void SetPlayer(GameObject player){
        this.player = player;
    }


    // Sets current time. Used to set time in client through a server force message
    // Currently sets ticks to 0 in client
    public void SetTime(uint days, byte hours, byte minutes){
        this.days = days;
        this.hours = hours;
        this.minutes = minutes;
        this.ticks = 0;

        if(isClient){
            this.faketicks = 0;
            SyncWorldClock();
        }
    }

    // Gets formatted h:m string
    public override string ToString(){
    	return hours.ToString("00") + ":" + minutes.ToString("00");
    }

    // Gets current passed seconds in a day
    public int ToSeconds(){
    	return hours*60 + minutes;
    }

    // Absolute ticks of the clock since day 0 at 00:00
    public long GetClockTick(){
        return (long)this.days*ticksForDays + (long)this.hours*ticksForHours + (long)this.minutes*ticksForMinute + (long)this.ticks;
    }

    // Absolute minutes of the clock since day 0 at 00:00
    public long GetWorldMinute(){
        return (long)this.days*MINUTES_FOR_DAY + this.hours*60 + this.minutes;
    }

    // Simulation ticks: the clock without its jumps (see clockShiftTicks). Never jumps, so the BUDScheduler and the age of unloaded chunks run on it
    public long GetBUDTick(){
        return GetClockTick() - this.clockShiftTicks;
    }

    public long GetClockShift(){return this.clockShiftTicks;}
    public void SetClockShift(long shift){this.clockShiftTicks = shift;}

    /*
    Server only: moves the clock to a time of the current day, forwards or backwards, without moving the simulation time
    Returns how many minutes the clock moved (negative when it went back)
    */
    public long JumpToTime(byte hours, byte minutes){
        long clockBefore = GetClockTick();
        long minuteBefore = GetWorldMinute();

        this.hours = hours;
        this.minutes = minutes;
        this.ticks = 0f;

        this.clockShiftTicks += GetClockTick() - clockBefore;

        return GetWorldMinute() - minuteBefore;
    }

    // Returns byte array representing current time for Chunk Header in RegionFile
    // Stored data is in format d:h:m:t
    public byte[] TimeHeader(){
        timeArray[0] = (byte)(this.days >> 24);
        timeArray[1] = (byte)(this.days >> 16);
        timeArray[2] = (byte)(this.days >> 8);
        timeArray[3] = (byte)this.days;
        timeArray[4] = this.hours;
        timeArray[5] = this.minutes;
        timeArray[6] = (byte)((int)this.ticks);

        return timeArray;
    }

    // Returns byte array representing current time for Chunk Header in RegionFile
    // Stored data is in format d:h:m:t
    public void TimeHeader(byte[] b){
        b[0] = (byte)(this.days >> 24);
        b[1] = (byte)(this.days >> 16);
        b[2] = (byte)(this.days >> 8);
        b[3] = (byte)this.days;
        b[4] = this.hours;
        b[5] = this.minutes;
        b[6] = (byte)((int)this.ticks);
    }

    // Reconstructs byte array read from RegionFile to a date string
    public string DateBytes(byte[] b){
        uint days;

        days = b[0];
        days = days << 8;
        days = days + b[1];
        days = days << 8;
        days = days + b[2];
        days = days << 8;
        days = days + b[3];

        return days.ToString() + ":" + b[4].ToString("00") + ":" + b[5].ToString("00") + ":" + b[6].ToString();
    }

    // Writes the simulation time (see GetBUDTick) in the d:h:m:t layout of TimeHeader. Used by chunk headers, so the age of unloaded chunks ignores clock jumps
    public void SimulationHeader(byte[] b){
        long simulation = Math.Max(0, GetBUDTick());
        uint days = (uint)(simulation / ticksForDays);
        long rest = simulation % ticksForDays;

        b[0] = (byte)(days >> 24);
        b[1] = (byte)(days >> 16);
        b[2] = (byte)(days >> 8);
        b[3] = (byte)days;
        b[4] = (byte)(rest / ticksForHours);
        b[5] = (byte)((rest % ticksForHours) / ticksForMinute);
        b[6] = (byte)(rest % ticksForMinute);
    }

    // Simulation ticks passed since a chunk header time (see SimulationHeader and DateBytes). Never negative
    public int TicksPassedFrom(string serializedTime){
        if(serializedTime == null)
            return 0;

        string[] splitString = serializedTime.Split(":");
        long then = (long)uint.Parse(splitString[0])*ticksForDays + (long)byte.Parse(splitString[1])*ticksForHours + (long)byte.Parse(splitString[2])*ticksForMinute + byte.Parse(splitString[3]);
        long passed = GetBUDTick() - then;

        return (int)Math.Clamp(passed, 0L, (long)int.MaxValue);
    }

    // Sets time based on byte[] read from WDAT file
    public void SetTime(byte[] byteArray){
        uint days;

        days = byteArray[0];
        days = days << 8;
        days = days + byteArray[1];
        days = days << 8;
        days = days + byteArray[2];
        days = days << 8;
        days = days + byteArray[3];

        this.days = days;
        this.hours = byteArray[4];
        this.minutes = byteArray[5];
        this.ticks = (float)(byteArray[6]);

    }

    // Runs every entity tick that is due. A backlog larger than MAX_ENTITY_CATCHUP_TICKS (a long stall) is dropped instead of making the next frames slower
    private void RunEntityTicks(){
        int steps = 0;

        while(this.entityTickAccumulator >= TimeOfDay.timeRate && steps < MAX_ENTITY_CATCHUP_TICKS){
            this.entityClock += TimeOfDay.timeRate * 1000.0;

            if(this.server != null)
                this.server.entityHandler.RunEntities();

            this.entityTickAccumulator -= TimeOfDay.timeRate;
            steps++;
        }

        // The clock still counts the dropped time, so it doesn't fall behind the clock of clients
        if(steps == MAX_ENTITY_CATCHUP_TICKS && this.entityTickAccumulator >= TimeOfDay.timeRate){
            this.entityClock += this.entityTickAccumulator * 1000.0;
            this.entityTickAccumulator = 0f;
        }
    }

    /*
    Server only: timestamp of the snapshots of dropped items and MOBs, in milliseconds. Wraps around safely, receivers only use deltas
        Frames run 0, 1 or more entity ticks, so the time of the frame would make entities look faster and slower than they are
        Spawns and movement of an entity must all use it, since clients compare them (SnapshotBuffer)
    */
    public uint GetEntityTimestamp(){
        return (uint)((ulong)Math.Round(this.entityClock) & 0xFFFFFFFF);
    }

    public float GetTicks(){
        return this.ticks;
    }

    public float GetFakeTicks(){
        return this.faketicks;
    }

    // Checks if a given string-formatted time is past compared to current time
    public bool IsPast(string givenTime){
        string[] given_split = new string[4];
        string[] current_split = new string[4];

        float given_t, current_t;
        byte given_m, current_m, given_h, current_h;
        uint given_d, current_d;

        given_split = givenTime.Split(':');
        current_split = this.Serialize().Split(':');

        given_t = (float)Convert.ToDouble(given_split[3]);
        given_m = (byte)Convert.ToByte(given_split[2]);
        given_h = (byte)Convert.ToByte(given_split[1]);
        given_d = (uint)Convert.ToInt32(given_split[0]);

        current_t = (float)Convert.ToDouble(current_split[3]);
        current_m = (byte)Convert.ToByte(current_split[2]);
        current_h = (byte)Convert.ToByte(current_split[1]);
        current_d = (uint)Convert.ToInt32(current_split[0]);

        if(given_d < current_d)
            return true;
        else if(given_h < current_h)
            return true;
        else if(given_m < current_m)
            return true;
        else if(given_t < current_t)
            return true;

        return false;
    }

    // Gets currentTime as string
    public string Serialize(){
        string returnString = this.days.ToString() + ":" + this.hours.ToString("00") + ":" + this.minutes.ToString("00") + ":" + Mathf.FloorToInt(this.ticks).ToString();
        return returnString;
    }
}