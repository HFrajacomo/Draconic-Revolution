using System;
using System.Collections.Generic;

/*
Give <item> <quantity>: puts items in the player's inventory, like picking them up. What doesn't fit drops where the player is
	item is a codename (BASE_Iron_Ore) or a name (Iron Ore), which can have spaces. The Server only knows the English names, so the client sends the codename
	quantity goes up to MAX_STACKS full stacks of the item
*/
public class GiveCommand : ConsoleCommand {
	private static readonly int MAX_STACKS = 64;
	private static readonly string CODENAME_PREFIX = "BASE_";

	public GiveCommand() : base("Give",
		"Gives you items. What doesn't fit in your inventory drops on the ground",
		true,
		new ConsoleParameter("item", "Codename or name of the item, like BASE_Iron_Ore or Iron Ore"),
		new ConsoleParameter("quantity", "How many to give, up to " + MAX_STACKS + " full stacks")){}

	// Every word but the last one is the item
	public override string[] GroupArguments(string[] words){
		if(words.Length <= 2)
			return words;

		return new string[]{string.Join(" ", words, 0, words.Length - 1), words[words.Length - 1]};
	}

	protected override bool ValidateArguments(string[] args, out string error){
		Item item = FindItem(args[0]);
		int quantity, max;

		if(item == null){
			error = "\"" + args[0] + "\" is not an item";
			return false;
		}

		max = MAX_STACKS * item.stacksize;

		if(!int.TryParse(args[1], out quantity) || quantity < 1 || quantity > max){
			error = "\"" + args[1] + "\" is not a quantity from 1 to " + max;
			return false;
		}

		error = null;
		return true;
	}

	public override string GetServerLine(string line, string[] args){
		return this.name + " " + FindItem(args[0]).codename + " " + args[1];
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		PlayerAI player = CombatCommandTargets.FindPlayer(context, out error) as PlayerAI;
		Item item = FindItem(args[0]);
		int quantity = int.Parse(args[1]);
		int left = quantity;
		int dropped;
		byte amount, taken;

		if(player == null)
			return ConsoleCommandResult.Fail(error);
		if(player.brainState.dead)
			return ConsoleCommandResult.Fail("You can't get items while you're dead");

		while(left > 0){
			amount = (byte)Math.Min(left, item.stacksize);
			taken = player.TakeItems(new ItemStack(item.GetID(), amount));
			left -= taken;

			// There is no room for more
			if(taken < amount)
				break;
		}

		player.SendTakenItems();
		dropped = left;

		while(left > 0){
			amount = (byte)Math.Min(left, item.stacksize);
			player.DropItem(new ItemStack(item.GetID(), amount));
			left -= amount;
		}

		return ConsoleCommandResult.Ok("Gave you " + quantity + " " + item.name + (dropped > 0 ? " (" + dropped + " dropped on the ground)" : ""));
	}

	/*
	The item can have spaces, so the quantity only starts after the whole name of one, or when the last word is a number
	*/
	public override int FindTyped(string[] words, bool endsWithSpace, out string partial, out int typedWords){
		int number;
		bool endsWithNumber = words.Length >= 2 && int.TryParse(words[words.Length - 1], out number);

		if(endsWithNumber || (endsWithSpace && FindItem(string.Join(" ", words)) != null)){
			partial = endsWithSpace ? "" : words[words.Length - 1];
			typedWords = endsWithSpace ? 0 : 1;
			return endsWithNumber && endsWithSpace ? 2 : 1;
		}

		partial = string.Join(" ", words);
		typedWords = words.Length;
		return 0;
	}

	// The items whose codename, with or without its prefix, or name starts with what was typed
	public override void AddSuggestions(int parameterIndex, string partial, int typedWords, List<ConsoleSuggestion> output){
		if(parameterIndex != 0)
			return;

		for(ushort i=1; i < ItemLoader.GetItemCount(); i++){
			Item item = ItemLoader.GetItem(i);

			if(StartsWith(item.codename, partial) || StartsWith(item.codename, CODENAME_PREFIX + partial) || StartsWith(item.name, partial) || StartsWith(item.GetDisplayName(), partial))
				output.Add(new ConsoleSuggestion(item.codename + "  <noparse>" + item.GetDisplayName() + "</noparse>", item.codename, typedWords));
		}
	}

	// The item with a codename, or with a name in English or in the player's language, ignoring case. Null if there is none
	private static Item FindItem(string text){
		for(ushort i=1; i < ItemLoader.GetItemCount(); i++){
			Item item = ItemLoader.GetItem(i);

			if(Same(item.codename, text) || Same(item.name, text) || Same(item.GetDisplayName(), text))
				return item;
		}

		return null;
	}

	private static bool Same(string a, string b){return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);}
	private static bool StartsWith(string text, string start){return text.StartsWith(start, StringComparison.OrdinalIgnoreCase);}
}
