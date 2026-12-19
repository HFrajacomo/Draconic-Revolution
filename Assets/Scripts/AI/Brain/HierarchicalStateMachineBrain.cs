using System;
using System.Collections.Generic;
using UnityEngine;

/*
Brain made of states (type "StateMachine")
	Every state may run one durative action and has rules: "when trigger, do an instant action and/or go to a state"
	States can have a parent: its rules apply to all its children. anyState rules apply to every state
	When an event happens, the selector is asked first (see StateSelector), then the rules that listen to that event are tested
	from the highest priority, and the first one that passes fires. Rule tables are built once, so this costs a single array lookup per event

	Death (Kill, when health reaches 0): the brain enters deathState and the entity is dead. From then on only the death state's own rules
	apply (no parents, no anyState, no selector), and they can't leave it. When its action ends and no rule handles it, the entity despawns.
	Without a deathState, or with a death state that has no action, the entity despawns at once
	Stagger (Stagger, when poise breaks): the running action stops, and the action of the current state starts again when the stagger ends.
	States entered while staggered wait for it to end too, so rules still change states during a stagger
	See Game Details/Entity_AI.md and Game Details/Combat.md
*/
[AIDoc("Hierarchical state machine driven by trigger rules: each state runs one durative action and has rules (when trigger, do an action and/or go to a state)")]
[Serializable]
public class HierarchicalStateMachineBrain : AIBrain{
	[AIDoc("State entered when spawned or loaded"), AIRef("STATE")]
	public string initialState;

	[AIDoc("Picks the top-level state. Left out: Triggers (states only change through the goto of rules)"), AIChild("selector"), AIOptional]
	[NonSerialized] public StateSelector selector;
	[AIDoc("The states. A state with a parent inherits its rules"), AIChild]
	[NonSerialized] public StateDef[] states;
	[AIDoc("Rules that apply in every state"), AIChild, AIOptional]
	[NonSerialized] public TriggerRule[] anyState;
	[AIDoc("State entered when its health reaches 0. Only its own rules apply there, and it can't be left. Left out: it despawns at once"), AIRef("STATE"), AIOptional]
	public string deathState;
	[NonSerialized] private int initialIndex;
	[NonSerialized] private int deathIndex = -1;
	[NonSerialized] private TriggerRule[][] deathRulesByEvent;
	[NonSerialized] private int ruleCount;
	[NonSerialized] private bool hasCooldowns;
	[NonSerialized] private Dictionary<string, int> stateIndexes;

	// Events handled per call of ProcessEvents. Keeps rules that bounce between states from freezing the Server, leaving the rest for the next tick
	private static readonly int MAX_EVENTS_PER_PASS = 64;


	public override void Parse(string json, string context){
		string value;
		List<string> elements;

		value = PolymorphicJson.GetValue(json, "selector");
		this.selector = value == null ? new TriggerSelector() : AITypeRegistry.CreateSelector(value, context + ".selector");

		this.anyState = ParseRules(PolymorphicJson.GetValue(json, "anyState"), context + ".anyState");

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "states"));
		this.states = new StateDef[elements.Count];

		if(elements.Count == 0)
			throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context} has no states");

		for(int i=0; i < elements.Count; i++){
			StateDef state = JsonUtility.FromJson<StateDef>(elements[i]);
			string stateContext = $"{context}.states[{state.name}]";

			PolymorphicJson.WarnUnknownKeys(elements[i], typeof(StateDef), stateContext, "action", "rules");

			value = PolymorphicJson.GetValue(elements[i], "action");
			state.action = value == null ? null : AITypeRegistry.CreateAction(value, stateContext + ".action");
			state.rules = ParseRules(PolymorphicJson.GetValue(elements[i], "rules"), stateContext + ".rules");

			this.states[i] = state;
		}
	}

	private TriggerRule[] ParseRules(string array, string context){
		List<string> elements = PolymorphicJson.SplitArray(array);
		TriggerRule[] rules = new TriggerRule[elements.Count];
		string value;

		for(int i=0; i < elements.Count; i++){
			string ruleContext = $"{context}[{i}]";
			TriggerRule rule = JsonUtility.FromJson<TriggerRule>(elements[i]);

			PolymorphicJson.WarnUnknownKeys(elements[i], typeof(TriggerRule), ruleContext, "trigger", "action");

			value = PolymorphicJson.GetValue(elements[i], "trigger");

			if(value == null)
				throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {ruleContext} has no trigger");

			rule.trigger = AITypeRegistry.CreateTrigger(value, ruleContext + ".trigger");

			value = PolymorphicJson.GetValue(elements[i], "action");
			rule.action = value == null ? null : AITypeRegistry.CreateAction(value, ruleContext + ".action");

			rules[i] = rule;
		}

		return rules;
	}

	public override void PostDeserialize(EntityDefinition definition){
		string context = definition.name;

		this.stateIndexes = new Dictionary<string, int>();

		for(int i=0; i < this.states.Length; i++){
			if(string.IsNullOrEmpty(this.states[i].name))
				throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: state {i} has no name");
			if(this.stateIndexes.ContainsKey(this.states[i].name))
				throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: state {this.states[i].name} is declared twice");

			this.states[i].index = i;
			this.stateIndexes.Add(this.states[i].name, i);
		}

		// Hierarchy
		foreach(StateDef state in this.states){
			state.parentIndex = string.IsNullOrEmpty(state.parent) ? -1 : FindState(state.parent, context);
			state.initialChildIndex = string.IsNullOrEmpty(state.initialChild) ? -1 : FindState(state.initialChild, context);
		}

		foreach(StateDef state in this.states){
			int depth = 0;

			for(int p = state.parentIndex; p >= 0; p = this.states[p].parentIndex){
				depth++;

				if(depth > this.states.Length)
					throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: the parents of state {state.name} form a loop");
			}

			if(state.initialChildIndex >= 0 && this.states[state.initialChildIndex].parentIndex != state.index)
				throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: initialChild {state.initialChild} of {state.name} isn't its child");
		}

		// States, actions and perceptions
		foreach(StateDef state in this.states){
			ResolveLeaf(state.index, context);

			state.perceptionMask = 0;

			if(state.perception != null){
				foreach(string name in state.perception)
					state.perceptionMask |= 1u << definition.GetPerceptionIndex(name);
			}

			if(state.action != null){
				state.action.PostDeserialize(definition);

				// Instant actions are expected in the death state (Despawn)
				if(!state.action.IsDurative() && state.name != this.deathState)
					Debug.LogWarning($"[HierarchicalStateMachineBrain] {context}: the action of state {state.name} is instant. It runs once when the state is entered");
			}
		}

		// Rules
		this.ruleCount = 0;
		this.hasCooldowns = false;

		PostDeserializeRules(this.anyState, definition, context);

		foreach(StateDef state in this.states)
			PostDeserializeRules(state.rules, definition, context);

		foreach(StateDef state in this.states)
			state.rulesByEvent = BuildRuleTable(state, false);

		this.initialIndex = ResolveLeaf(FindState(this.initialState, context), context);

		PostDeserializeDeath(context);

		this.selector.PostDeserialize(definition, this);
	}

	private void PostDeserializeRules(TriggerRule[] rules, EntityDefinition definition, string context){
		foreach(TriggerRule rule in rules){
			rule.ruleIndex = this.ruleCount;
			this.ruleCount++;

			rule.trigger.PostDeserialize(definition);
			rule.gotoIndex = string.IsNullOrEmpty(rule.@goto) ? -1 : FindState(rule.@goto, context);
			rule.cooldownTicks = EntityDefinition.SecondsToTicks(rule.cooldownSeconds);

			if(rule.cooldownTicks > 0)
				this.hasCooldowns = true;

			if(rule.action != null){
				rule.action.PostDeserialize(definition);

				if(rule.action.IsDurative())
					throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: rules can only fire instant actions. Put {rule.action.type} in a state and goto it");
			}

			if(rule.action == null && rule.gotoIndex < 0)
				Debug.LogWarning($"[HierarchicalStateMachineBrain] {context}: a rule on {rule.trigger.type} has no action and no goto");
		}
	}

	private void PostDeserializeDeath(string context){
		StateDef death;

		this.deathIndex = -1;
		this.deathRulesByEvent = null;

		if(string.IsNullOrEmpty(this.deathState))
			return;

		this.deathIndex = FindState(this.deathState, context);
		death = this.states[this.deathIndex];

		if(death.initialChildIndex >= 0)
			throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: deathState {this.deathState} can't have children");

		foreach(StateDef state in this.states){
			if(state.parentIndex == this.deathIndex)
				throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: deathState {this.deathState} can't be the parent of {state.name}");
		}

		foreach(TriggerRule rule in death.rules){
			if(rule.gotoIndex >= 0)
				throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: rules of deathState {this.deathState} can't goto other states");
		}

		this.deathRulesByEvent = BuildRuleTable(death, true);
	}

	/*
	Gathers the rules of a state, its parents and anyState, split by event and sorted by priority (ties keep the most specific first)
		ownOnly: only the state's own rules (the death state)
	*/
	private TriggerRule[][] BuildRuleTable(StateDef state, bool ownOnly){
		List<TriggerRule> ordered = new List<TriggerRule>();
		int eventCount = (int)EntityEventType.COUNT;
		List<TriggerRule>[] byEvent = new List<TriggerRule>[eventCount];
		TriggerRule[][] table;
		TriggerRule rule;
		int ev;

		if(ownOnly){
			ordered.AddRange(state.rules);
		}
		else{
			for(int s = state.index; s >= 0; s = this.states[s].parentIndex)
				ordered.AddRange(this.states[s].rules);

			ordered.AddRange(this.anyState);
		}

		// Stable insertion sort by descending priority
		for(int i=1; i < ordered.Count; i++){
			rule = ordered[i];
			int j = i - 1;

			while(j >= 0 && ordered[j].priority < rule.priority){
				ordered[j+1] = ordered[j];
				j--;
			}

			ordered[j+1] = rule;
		}

		foreach(TriggerRule r in ordered){
			ev = (int)r.trigger.GetEventType();

			if(byEvent[ev] == null)
				byEvent[ev] = new List<TriggerRule>();

			byEvent[ev].Add(r);
		}

		table = new TriggerRule[eventCount][];

		for(int i=0; i < eventCount; i++){
			if(byEvent[i] != null)
				table[i] = byEvent[i].ToArray();
		}

		return table;
	}

	private int FindState(string name, string context){
		int index;

		if(name == null || !this.stateIndexes.TryGetValue(name, out index))
			throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: state {name} doesn't exist");

		return index;
	}

	// Follows initialChild down to a state with no children
	private int ResolveLeaf(int index, string context=null){
		int depth = 0;

		while(this.states[index].initialChildIndex >= 0){
			index = this.states[index].initialChildIndex;
			depth++;

			if(depth > this.states.Length)
				throw new DeserializationErrorException($"[HierarchicalStateMachineBrain] {context}: initialChild chain forms a loop");
		}

		return index;
	}

	public int GetStateIndex(string name){
		int index;

		if(this.stateIndexes.TryGetValue(name, out index))
			return index;

		return -1;
	}

	// Runtime -----------------------------------------------

	public override void Initialize(AbstractAI ai){
		ai.brainState = default(BrainState);

		if(this.hasCooldowns)
			ai.brainState.ruleCooldowns = new long[this.ruleCount];

		EntityEvent cause = new EntityEvent(EntityEventType.NONE);
		EnterState(ai, this.initialIndex, in cause);
	}

	public override void ProcessEvents(AbstractAI ai){
		EntityEvent e;
		int handled = 0;

		while(handled < MAX_EVENTS_PER_PASS && !ai.markedForDelete && ai.events.TryPop(out e)){
			HandleEvent(ai, in e);
			handled++;
		}
	}

	private void HandleEvent(AbstractAI ai, in EntityEvent e){
		TriggerRule[] rules;

		if(ai.brainState.dead){
			rules = this.deathRulesByEvent[(int)e.type];

			// The death is over: nothing else to do
			if(!TryFire(ai, rules, in e) && e.type == EntityEventType.ACTION_FINISHED && !ai.markedForDelete)
				ai.Despawn();

			return;
		}

		int selected = this.selector.OnEvent(ai, this, in e);

		if(selected >= 0){
			ChangeState(ai, selected, in e);
			return;
		}

		rules = this.states[ai.brainState.state].rulesByEvent[(int)e.type];
		TryFire(ai, rules, in e);
	}

	// Fires the first rule that passes. False when none did
	private bool TryFire(AbstractAI ai, TriggerRule[] rules, in EntityEvent e){
		if(rules == null)
			return false;

		long now = ai.GetHandler().currentTick;
		TriggerRule rule;

		for(int i=0; i < rules.Length; i++){
			rule = rules[i];

			if(rule.cooldownTicks > 0 && ai.brainState.ruleCooldowns[rule.ruleIndex] > now)
				continue;
			if(!rule.trigger.Evaluate(ai, in e))
				continue;

			Fire(ai, rule, in e, now);
			return true;
		}

		return false;
	}

	private void Fire(AbstractAI ai, TriggerRule rule, in EntityEvent e, long now){
		if(rule.cooldownTicks > 0)
			ai.brainState.ruleCooldowns[rule.ruleIndex] = now + rule.cooldownTicks;

		if(rule.action != null){
			rule.action.OnStart(ai, in e);

			if(ai.markedForDelete)
				return;
		}

		if(rule.gotoIndex >= 0)
			ChangeState(ai, rule.gotoIndex, in e);
	}

	// Leaves the current state and enters another one (or re-enters the same one)
	public void ChangeState(AbstractAI ai, int index, in EntityEvent cause){
		StateDef current = this.states[ai.brainState.state];

		if(ai.brainState.actionRunning){
			ai.brainState.actionRunning = false;
			current.action.OnEnd(ai);
		}

		EnterState(ai, ResolveLeaf(index), in cause);
	}

	private void EnterState(AbstractAI ai, int index, in EntityEvent cause){
		StateDef state = this.states[index];
		long now = ai.GetHandler().currentTick;

		ai.brainState.state = index;
		ai.brainState.stateEnterTick = now;
		ai.brainState.actionRunning = false;
		ai.brainState.pendingRestart = false;
		ai.actionContext.Reset();

		if(state.action == null)
			return;

		// Staggered: the action starts when the stagger ends (TickAction)
		if(now < ai.brainState.staggerUntilTick){
			ai.brainState.pendingRestart = true;
			return;
		}

		StartAction(ai, state, in cause);
	}

	private void StartAction(AbstractAI ai, StateDef state, in EntityEvent cause){
		ActionStatus status = state.action.OnStart(ai, in cause);

		if(ai.markedForDelete)
			return;

		if(status == ActionStatus.RUNNING)
			ai.brainState.actionRunning = true;
		else
			ai.events.Push(new EntityEvent(EntityEventType.ACTION_FINISHED, status == ActionStatus.SUCCESS ? 1 : 0));
	}

	public override void TickAction(AbstractAI ai){
		StateDef state = this.states[ai.brainState.state];
		ActionStatus status;

		if(ai.brainState.pendingRestart){
			if(ai.GetHandler().currentTick < ai.brainState.staggerUntilTick)
				return;

			EntityEvent cause = new EntityEvent(EntityEventType.NONE);

			ai.brainState.pendingRestart = false;
			ai.actionContext.Reset();
			StartAction(ai, state, in cause);
			return;
		}

		if(!ai.brainState.actionRunning)
			return;

		status = state.action.OnTick(ai);

		if(ai.markedForDelete || status == ActionStatus.RUNNING)
			return;

		ai.brainState.actionRunning = false;
		state.action.OnEnd(ai);
		ai.events.Push(new EntityEvent(EntityEventType.ACTION_FINISHED, status == ActionStatus.SUCCESS ? 1 : 0));
	}

	public override uint GetPerceptionMask(AbstractAI ai){
		return this.states[ai.brainState.state].perceptionMask;
	}

	public override bool IsBodyEnabled(AbstractAI ai){
		return !this.states[ai.brainState.state].disableBody;
	}

	public override bool HasActiveWork(AbstractAI ai){
		StateDef state = this.states[ai.brainState.state];

		if(state.perceptionMask != 0 || ai.brainState.pendingRestart)
			return true;

		return ai.brainState.actionRunning && state.action.KeepsAwake();
	}

	// Combat ------------------------------------------------

	public override bool Kill(AbstractAI ai){
		EntityEvent cause;

		if(this.deathIndex < 0)
			return false;
		if(ai.brainState.dead)
			return true;

		cause = new EntityEvent(EntityEventType.NONE);
		ai.brainState.dead = true;
		ai.brainState.staggerUntilTick = 0;
		ai.brainState.pendingRestart = false;

		ChangeState(ai, this.deathIndex, in cause);

		// A death with nothing to do is over at once
		if(this.states[this.deathIndex].action == null && !ai.markedForDelete)
			ai.Despawn();

		return true;
	}

	public override void Stagger(AbstractAI ai, long untilTick){
		StateDef state;

		if(ai.brainState.dead)
			return;

		if(untilTick > ai.brainState.staggerUntilTick)
			ai.brainState.staggerUntilTick = untilTick;

		if(!ai.brainState.actionRunning)
			return;

		state = this.states[ai.brainState.state];
		ai.brainState.actionRunning = false;
		ai.brainState.pendingRestart = true;
		state.action.OnEnd(ai);
	}
}
