using System.Text;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TimerUpdate : MonoBehaviour
{
	public TimeOfDay timer;
	public TextMeshProUGUI str;
	public Image panel; // The box around the clock
	public TextMeshProUGUI biome;
    public Transform character;
	public ChunkLoader cl;
    private StringBuilder sb = new StringBuilder();

    private CastCoord currentPos;

    void Awake(){
        this.cl.clock = this;
        RefreshTheme();
    }

    // Dresses the clock in the player's UI theme. Also called when the theme changes inside a world (GameSettingsApplier)
    public void RefreshTheme(){
        this.panel.sprite = JournalArt.GetSprite(JournalArt.TOOLTIP);
        JournalArt.Stretch(this.panel);
        this.str.color = JournalArt.LIGHT_TEXT;
    }

    // Update is called once per frame
    void Update()
    {
        if(!cl.PLAYERSPAWNED)
            return;

        this.currentPos = WorldOrigin.ToCastCoord(character.position);
        Vector3 absolutePos = WorldOrigin.ToAbsolute(character.position);

    	str.text = timer.ToString();

    	// One line under the clock: "X Y Z | Biome | (chunkX, chunkZ, layer)"
    	if(cl.Contains(this.currentPos.GetChunkPos())){
            sb.Append(Mathf.RoundToInt(absolutePos.x));
            sb.Append(' ');
            sb.Append(Mathf.CeilToInt(absolutePos.y%Chunk.chunkDepth));
            sb.Append(' ');
            sb.Append(Mathf.RoundToInt(absolutePos.z));
            sb.Append(" | ");
            sb.Append(BiomeLoader.GetName(cl.Get(this.currentPos.GetChunkPos()).biome));
            sb.Append(" | ");
            sb.Append(this.currentPos.GetChunkPos().ToString());

            biome.text = sb.ToString();
            sb.Clear();
        }
    }
}
