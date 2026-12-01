using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class StructureGroup
{
    public string name;
    public StructSpawn[] structData;

    public void AddStructureGroup(Biome b, GenerationBuilder builder){
        foreach(StructSpawn s in structData){
            s.AddToSpawn(b, builder);
        }
    }
}