using System;
using System.Collections.Generic;
using static System.Environment;
using UnityEngine;
using UnityEngine.SceneManagement;

public class GameLoader : MonoBehaviour {
	public GameObject prefabObjects;
	public bool testScene = false;

	private bool isClient = true;
	private VoxelLoader voxelLoader;
	private ItemLoader itemLoader;
	private ShaderLoader shaderLoader;
	private AudioLoader audioLoader;
	private StructureLoader structureLoader;
	private AnimationLoader animationLoader;
	private InventoryLoader inventoryLoader;
	private ActionLoader actionLoader;
	private AttachmentLoader attachmentLoader;
	private AmbientLoader ambientLoader;
	private WorldGenerationLoader worldGenerationLoader;
	private BiomeLoader biomeLoader;
	private AnchorLoader anchorLoader;
	private ParticleEmissionLoader particleEmissionLoader;
	private EntityLoader entityLoader;
	private SpawnLoader spawnLoader;
	private AttackLoader attackLoader;
	private LocalizationLoader localizationLoader;
	private MenuStageLoader menuStageLoader;
	private RecipeLoader recipeLoader;
	private SkillTreeLoader skillTreeLoader;

	private static readonly string SERVER_SCENE = "Assets/Scenes/Server.unity";

	void Awake(){
		if(!testScene){
			if(SceneUtility.GetScenePathByBuildIndex(1) == SERVER_SCENE){
				this.isClient = false;
			}
		}
	}

	void Start(){
		this.shaderLoader = new ShaderLoader(this.isClient);
		this.itemLoader = new ItemLoader(this.isClient);
		this.voxelLoader = new VoxelLoader(this.isClient, this.prefabObjects);
		this.audioLoader = new AudioLoader(this.isClient);
		this.structureLoader = new StructureLoader(this.isClient);
        this.animationLoader = new AnimationLoader(this.isClient);
        this.inventoryLoader = new InventoryLoader(this.isClient);
        this.actionLoader = new ActionLoader(this.isClient);
        this.attachmentLoader = new AttachmentLoader(this.isClient);
        this.ambientLoader = new AmbientLoader(this.isClient);
        this.worldGenerationLoader = new WorldGenerationLoader(this.isClient);
        this.biomeLoader = new BiomeLoader(this.isClient);
        this.anchorLoader = new AnchorLoader(this.isClient);
        this.particleEmissionLoader = new ParticleEmissionLoader(this.isClient);
		this.entityLoader = new EntityLoader(this.isClient);
		this.spawnLoader = new SpawnLoader(this.isClient);
		this.attackLoader = new AttackLoader(this.isClient);
		this.localizationLoader = new LocalizationLoader(this.isClient);
		this.menuStageLoader = new MenuStageLoader(this.isClient);
		this.recipeLoader = new RecipeLoader();
		this.skillTreeLoader = new SkillTreeLoader();
		
		// Texts in every language (client only): menus show them as soon as they open
		this.localizationLoader.Load();
		this.shaderLoader.Load();
		this.itemLoader.Load();
		// Recipes name items
		this.recipeLoader.Load();
		this.voxelLoader.Load();
		// Anchors read block names
		this.anchorLoader.Load();
		this.audioLoader.Load();
		this.structureLoader.Load();
		// Biomes read voxels, structure groups and ambiences, so they load after them
		this.ambientLoader.Load();
		this.worldGenerationLoader.Load();
		this.biomeLoader.Load();
		// Stages behind menus name voxels, structures, ambiences and biomes
		this.menuStageLoader.Load();
		// Particle emitters read Anchors and biome codenames
		this.particleEmissionLoader.Load();
		// Attacks and factions: battle styles (AnimationLoader) and entities name them
		this.attackLoader.Load();
		this.animationLoader.Load();
		this.inventoryLoader.Load();
		this.actionLoader.Load();
		// Skill trees name items, voxels and actions
		this.skillTreeLoader.Load();
		this.attachmentLoader.Load();
		// Entity definitions can name any other content, so they load last
		this.entityLoader.Load();
		// Spawn tables name entities, biomes and voxels
		this.spawnLoader.Load();


		this.itemLoader.RunPostDeserializationRoutine();
		this.voxelLoader.RunPostDeserializationRoutine();
		this.structureLoader.RunPostDeserializationRoutine();
		this.actionLoader.RunPostDeserializationRoutine();
		this.entityLoader.RunPostDeserializationRoutine();
		this.spawnLoader.RunPostDeserializationRoutine();

		if(!testScene){
			if(this.isClient)
				SceneManager.LoadScene("Menu");
			else
				SceneManager.LoadScene("Server");
		}
	}
}