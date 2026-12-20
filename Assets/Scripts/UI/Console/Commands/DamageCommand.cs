using System;

/*
Damage <amount> [type] [element]: damages the nearest MOB (within CombatCommandTargets.MOB_RADIUS) through the whole damage pipeline
	The amount is the raw amount: the MOB's defense against type and its resistance to element reduce it (DamageResolver)
	type: SLASH, PIERCE, BLUNT, MAGIC or TRUE (default TRUE). element: NONE, FIRE, COLD, LIGHTNING, POISON, CURSE or VOXEL_BREAK (default NONE)
	Resolved at the end of the next entity tick, like every hit
*/
public class DamageCommand : ConsoleCommand {
	private static readonly float MAX_AMOUNT = 65535f;

	public DamageCommand() : base("Damage",
		"Damages the nearest MOB through the damage pipeline",
		true,
		new ConsoleParameter("amount", "Raw damage, before the MOB's defense and resistance"),
		new ConsoleParameter("type", "SLASH, PIERCE, BLUNT, MAGIC or TRUE. TRUE if left out", Enum.GetNames(typeof(AttackType)), optional:true),
		new ConsoleParameter("element", "NONE, FIRE, COLD, LIGHTNING, POISON, CURSE or VOXEL_BREAK. NONE if left out", Enum.GetNames(typeof(Element)), optional:true)){}

	protected override bool ValidateArguments(string[] args, out string error){
		float amount;
		AttackType type;
		Element element;

		if(!float.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out amount) || amount <= 0f || amount > MAX_AMOUNT){
			error = "\"" + args[0] + "\" is not an amount from 1 to " + MAX_AMOUNT;
			return false;
		}
		if(args.Length > 1 && !Enum.TryParse(args[1], true, out type)){
			error = "\"" + args[1] + "\" is not an attack type: " + string.Join(", ", Enum.GetNames(typeof(AttackType)));
			return false;
		}
		if(args.Length > 2 && !Enum.TryParse(args[2], true, out element)){
			error = "\"" + args[2] + "\" is not an element: " + string.Join(", ", Enum.GetNames(typeof(Element)));
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		float amount = float.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture);
		AttackType type = args.Length > 1 ? (AttackType)Enum.Parse(typeof(AttackType), args[1], true) : AttackType.TRUE;
		Element element = args.Length > 2 ? (Element)Enum.Parse(typeof(Element), args[2], true) : Element.NONE;
		string error;
		MobAI mob = CombatCommandTargets.FindNearestMob(context, out error);

		if(mob == null)
			return ConsoleCommandResult.Fail(error);
		if(!TargetResolver.IsHittable(mob))
			return ConsoleCommandResult.Fail(CombatCommandTargets.Describe(mob) + " can't be hit (invulnerable)");

		context.server.entityHandler.combat.QueueDamage(mob, amount, type, element);
		return ConsoleCommandResult.Ok("Dealing " + amount + " " + type + " " + element + " to " + CombatCommandTargets.Describe(mob));
	}
}
