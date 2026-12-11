using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class StructSpawn
{
    public string structName;
    public int quantity;
    public float chance;
    public int depth;
    public int hardSetDepth;
    public bool hasRange;
    public int minHeight;
    public bool onWater;

    public void AddToSpawn(Biome biome, GenerationBuilder builder){
        if(!StructureLoader.HasStructure(this.structName)){
            builder.Error($"structureGroups: structure '{this.structName}' isn't registered in STRUCTURE_LIST");
            return;
        }

        StructureSpawnEntry entry = new StructureSpawnEntry();

        entry.structure = StructureLoader.GetStructureID(this.structName);
        entry.quantity = this.quantity;
        entry.chance = this.chance;
        entry.depth = this.depth;
        entry.hardSetDepth = this.hardSetDepth;
        entry.hasRange = this.hasRange;
        entry.minHeight = this.minHeight;
        entry.onWater = this.onWater;
        entry.salt = StructureHash.EntrySalt(this.structName, biome.structures.Count);

        biome.structures.Add(entry);
    }
}
