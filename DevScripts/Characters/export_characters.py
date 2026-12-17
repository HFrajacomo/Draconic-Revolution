"""
Exports Assets/Resources/CharacterModels/Characters.fbx, the file the game loads (Resources path CharacterModels/Characters):
every C2_ mesh, CharacterArmature and every animation (each action of Characters.blend becomes a take).

	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/export_characters.py

finalize_characters.py runs it after saving the .blend. Run it alone after editing animations or anything else in
Blender (with the file closed). The .blend itself is never saved by this script.

Settings follow SOPs/add_new_character_model.md: armature and meshes only, Z forward, Apply Unit, Use Space
Transform and Apply Transform on. The meshes are moved out of the armature for the export (keeping their
transform and Armature modifier), so every part is a direct child of the FBX root, next to CharacterArmature.
ModelHandler looks parts up by name anywhere in the file, so this is only for a tidy hierarchy.

Animations: every action is baked as a take named "CharacterArmature|<action>", which is the name
EditorTools/AnimationControlBuilder.cs looks for, on every frame and without key reduction (Unity's import keeps
them as they are). BodyShape is set to its rest value (0.5) first, so the shape bones are baked at rest.
"""
import bpy, os

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
FBX_OUT = os.path.join(REPO, 'Assets', 'Resources', 'CharacterModels', 'Characters.fbx')

def export(path=FBX_OUT):
	arm = bpy.data.objects.get('CharacterArmature')
	if arm is None: raise SystemExit('[C2] CharacterArmature is missing from the file')
	meshes = [ob for ob in bpy.data.objects if ob.type == 'MESH' and ob.name.startswith('C2_')]

	for lc in bpy.context.view_layer.layer_collection.children:		# hidden collections would be skipped
		def show(c):
			c.exclude = False; c.hide_viewport = False
			for ch in c.children: show(ch)
		show(lc)
	for ob in meshes + [arm]:
		ob.hide_set(False); ob.hide_viewport = False
		mw = ob.matrix_world.copy()
		ob.parent = None
		ob.matrix_world = mw

	# The takes are baked from the armature as it is shown: in Rest Position every take would hold the rest pose
	if arm.data.pose_position != 'POSE':
		print('[C2] CharacterArmature was in Rest Position: switched to Pose Position for the export')
		arm.data.pose_position = 'POSE'

	# Rest state before baking: no active action, rest body shape
	if arm.animation_data is not None:
		arm.animation_data.action = None
	if 'BodyShape' in arm:
		arm['BodyShape'] = 0.5
	bpy.context.view_layer.update()

	bpy.ops.export_scene.fbx(
		filepath=path,
		use_selection=False,
		object_types={'ARMATURE', 'MESH'},
		axis_forward='Z',
		axis_up='Y',
		apply_unit_scale=True,
		use_space_transform=True,
		bake_space_transform=True,
		mesh_smooth_type='OFF',
		use_mesh_modifiers=False,		# the Armature modifier must stay a skin, not be baked into the mesh
		add_leaf_bones=True,			# "_end" leaf bones (CharacterSkeleton and ModelHandler skip them)
		bake_anim=True,
		bake_anim_use_all_bones=True,
		bake_anim_use_nla_strips=False,
		bake_anim_use_all_actions=True,
		bake_anim_force_startend_keying=True,
		bake_anim_step=1.0,
		bake_anim_simplify_factor=0.0,	# every frame keyed, no reduction
		embed_textures=False,
		path_mode='AUTO',
	)
	return 'exported %s (%d meshes: %s; %d actions)' % (path, len(meshes), ', '.join(sorted(ob.name for ob in meshes)), len(bpy.data.actions))

if __name__ == '__main__':
	print('[C2] ' + export())
