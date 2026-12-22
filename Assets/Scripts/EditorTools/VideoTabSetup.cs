#if UNITY_EDITOR

using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;

/*
Builds the Options menu's video rows in the Menu scene. Both tools are safe to run again
Editor Tools/Options/Build Video Tab
	Adds the Display rows to the top of the Options menu's Video tab, in the Menu scene: Window Mode, Resolution, VSync, FPS Limit and
	Brightness. Each row is a label and a control, like the tab's other rows (its GridLayoutGroup places them in two columns):
		labels are copies of FOV_label, bound to their localization key
		dropdowns are made and styled like the Language tab's (LocalizationSetup.CreateDropdown and StyleDropdown)
		the VSync toggle is a copy of particles_toggle, and the Brightness slider a copy of FOV_slider (-100 to 100)
	Copies come with the events of what they were copied from (ToggleParticles, UpdateFOV), so those are removed: OptionsMenu wires the
	Display rows in code. Wires OptionsMenu's windowMode_dropdown, resolution_dropdown, vsync_toggle, fpsCap_dropdown and brightness_slider
	Safe to run again: a row that exists already (found by name) is kept and only restyled, rebound and rewired
Editor Tools/Options/Build Graphics Tab
	Adds the Graphics tab (a copy of the Admin tab, emptied) and its button (a copy of the Admin tab's button, after the Video one, whose
	hover opens the Graphics tab). The tab holds the quality dropdowns (Preset, Shadows, Ambient Occlusion, Reflections, Fog Quality,
	Anti-Aliasing, Post-processing), then the Foliage Distance, Particles and Grass Shadows rows, moved from the Video tab with their
	events. Fits the six tab buttons inside MenuDIV and wires OptionsMenu's graphicsTab, graphicsButton and the quality dropdowns.
	Run Localization/Bind Scene Texts afterwards: the moved labels' paths changed
Each run ends with a report (dialog and Console)
See Game Details/Graphics_Options.md
*/
public static class VideoTabSetup{
	private static readonly string DIALOG_TITLE = "Build Video Tab";
	private static readonly string VIDEO_CONTENT = LocalizationSetup.OPTIONS_CONTENT + "Content (Video Tab)";

	// What the new rows are copied from, in the Video tab
	private static readonly string LABEL_TO_CLONE = "FOV_label";
	private static readonly string SLIDER_TO_CLONE = "FOV_slider";
	private static readonly string TOGGLE_TO_CLONE = "particles_toggle";

	// Brightness slider's range: hundredths of an EV (see Configurations.brightness)
	private static readonly float BRIGHTNESS_MIN = -100f;
	private static readonly float BRIGHTNESS_MAX = 100f;

	// Graphics tab
	private static readonly string ADMIN_CONTENT = "Content (Admin Tab)";
	private static readonly string GRAPHICS_CONTENT = "Content (Graphics Tab)";
	private static readonly string ADMIN_BUTTON = "AdminTabButton";
	private static readonly string VIDEO_BUTTON = "VideoTabButton";
	private static readonly string GRAPHICS_BUTTON = "GraphicsTabButton";
	private static readonly string GRAPHICS_TAB_KEY = "options.tab.graphics";

	// The Graphics tab's quality rows, in order: object names, English label and label key. All are dropdowns
	private static readonly (string name, string text, string key)[] QUALITY_ROWS = {
		("Preset", "Preset", "options.graphics.preset"),
		("Shadows", "Shadows", "options.graphics.shadows"),
		("AmbientOcclusion", "Ambient Occlusion", "options.graphics.ambient_occlusion"),
		("Reflections", "Reflections", "options.graphics.reflections"),
		("FogQuality", "Fog Quality", "options.graphics.fog_quality"),
		("AntiAliasing", "Anti-Aliasing", "options.graphics.anti_aliasing"),
		("PostProcessing", "Post-processing", "options.graphics.post_processing"),
	};

	// Rows moved from the Video tab to the Graphics tab, under the quality rows (scene names, trimmed)
	private static readonly string[] MOVED_ROWS = {"FoliageRenderDistance_label", "FoliageRenderDistance_slider", "particles_label", "particles_toggle", "grassShadow_label", "grassShadows_toggle"};

	private enum Control{DROPDOWN, TOGGLE, SLIDER}

	// The rows, in the order they are shown at the top of the tab: object names, English label, label key and control
	private static readonly (string name, string text, string key, Control control)[] ROWS = {
		("WindowMode", "Window Mode", "options.video.window_mode", Control.DROPDOWN),
		("Resolution", "Resolution", "options.video.resolution", Control.DROPDOWN),
		("VSync", "VSync", "options.video.vsync", Control.TOGGLE),
		("FPSCap", "FPS Limit", "options.video.fps_cap", Control.DROPDOWN),
		("Brightness", "Brightness", "options.video.brightness", Control.SLIDER),
	};


	[MenuItem("Editor Tools/Options/Build Video Tab")]
	private static void BuildVideoTab(){
		StringBuilder report = new StringBuilder();
		bool success = false;

		if(!LocalizationSetup.OpenMenuScene(out Scene scene, out SceneSetup[] sceneSetup))
			return;

		try{
			success = Build(scene, report);

			if(success){
				EditorSceneManager.MarkSceneDirty(scene);
				EditorSceneManager.SaveScene(scene);
			}
		}
		catch(Exception e){
			report.AppendLine("ERROR: " + e);
			success = false;
		}
		finally{
			if(sceneSetup.Length > 0)
				EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
		}

		if(success)
			Debug.Log($"[VideoTabSetup] {DIALOG_TITLE}: done\n" + report);
		else
			Debug.LogError($"[VideoTabSetup] {DIALOG_TITLE}: stopped\n" + report);

		EditorUtility.DisplayDialog(DIALOG_TITLE, (success ? "Done." : "Stopped, the scene was not saved.") + " The Console has the details.\n\n" + report, "OK");
	}

	[MenuItem("Editor Tools/Options/Build Graphics Tab")]
	private static void BuildGraphicsTab(){
		StringBuilder report = new StringBuilder();
		bool success = false;

		if(!LocalizationSetup.OpenMenuScene(out Scene scene, out SceneSetup[] sceneSetup))
			return;

		try{
			success = BuildGraphics(scene, report);

			if(success){
				EditorSceneManager.MarkSceneDirty(scene);
				EditorSceneManager.SaveScene(scene);
			}
		}
		catch(Exception e){
			report.AppendLine("ERROR: " + e);
			success = false;
		}
		finally{
			if(sceneSetup.Length > 0)
				EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
		}

		if(success)
			Debug.Log("[VideoTabSetup] Build Graphics Tab: done\n" + report);
		else
			Debug.LogError("[VideoTabSetup] Build Graphics Tab: stopped\n" + report);

		EditorUtility.DisplayDialog("Build Graphics Tab", (success ? "Done. Run Editor Tools/Localization/Bind Scene Texts next." : "Stopped, the scene was not saved.") + " The Console has the details.\n\n" + report, "OK");
	}

	private static bool BuildGraphics(Scene scene, StringBuilder report){
		OptionsMenu menu = LocalizationSetup.FindInScene<OptionsMenu>(scene);
		Transform video = LocalizationSetup.FindByPath(scene, VIDEO_CONTENT);
		Transform admin = LocalizationSetup.FindByPath(scene, LocalizationSetup.OPTIONS_CONTENT + ADMIN_CONTENT);
		Transform adminButton = LocalizationSetup.FindByPath(scene, LocalizationSetup.OPTIONS_TABS + ADMIN_BUTTON);
		Transform labelTemplate, graphics, button, tabButtons;
		int sibling = 0;

		if(menu == null || video == null || admin == null || adminButton == null){
			report.AppendLine($"ERROR: the OptionsMenu, {VIDEO_CONTENT}, {ADMIN_CONTENT} or {ADMIN_BUTTON} was not found: they were renamed or moved, so update VideoTabSetup");
			return false;
		}

		labelTemplate = FindChild(video, LABEL_TO_CLONE);

		if(labelTemplate == null || labelTemplate.GetComponent<Text>() == null){
			report.AppendLine($"ERROR: the Video tab has no {LABEL_TO_CLONE} (Text) to copy the labels from");
			return false;
		}

		// The tab: a copy of the Admin tab without its rows, after the Video tab
		graphics = FindChild(admin.parent, GRAPHICS_CONTENT);

		if(graphics == null){
			graphics = UnityEngine.Object.Instantiate(admin.gameObject, admin.parent).transform;
			graphics.name = GRAPHICS_CONTENT;

			for(int i = graphics.childCount - 1; i >= 0; i--)
				UnityEngine.Object.DestroyImmediate(graphics.GetChild(i).gameObject);

			report.AppendLine($"Made {GRAPHICS_CONTENT} from {ADMIN_CONTENT}");
		}
		else{
			report.AppendLine($"{GRAPHICS_CONTENT} exists already, kept");
		}

		graphics.SetSiblingIndex(video.GetSiblingIndex() + 1);
		graphics.gameObject.SetActive(false);

		// The quality rows
		foreach(var row in QUALITY_ROWS){
			Text label = MakeLabel(graphics, labelTemplate, row.name + "_label", row.text, row.key, report);
			Dropdown dropdown;

			label.transform.SetSiblingIndex(sibling++);
			dropdown = MakeDropdown(graphics, row.name + "_dropdown", label, menu, report);
			dropdown.transform.SetSiblingIndex(sibling++);
		}

		// Foliage Distance, Particles and Grass Shadows, moved with their events
		foreach(string name in MOVED_ROWS){
			Transform row = FindChild(video, name);

			if(row != null){
				row.SetParent(graphics, false);
				report.AppendLine($"Moved {name} from the Video tab");
			}
			else{
				row = FindChild(graphics, name);
			}

			if(row == null){
				report.AppendLine($"WARNING: {name} is in neither tab: it was renamed, so update MOVED_ROWS");
				continue;
			}

			row.SetSiblingIndex(sibling++);
		}

		// The button: a copy of the Admin tab's button, after the Video one, whose hover opens the Graphics tab
		tabButtons = adminButton.parent;
		button = FindChild(tabButtons, GRAPHICS_BUTTON);

		if(button == null){
			Transform videoButton = FindChild(tabButtons, VIDEO_BUTTON);

			button = UnityEngine.Object.Instantiate(adminButton.gameObject, tabButtons).transform;
			button.name = GRAPHICS_BUTTON;
			button.SetSiblingIndex(videoButton != null ? videoButton.GetSiblingIndex() + 1 : adminButton.GetSiblingIndex());
			report.AppendLine($"Made {GRAPHICS_BUTTON} from {ADMIN_BUTTON}");
		}
		else{
			report.AppendLine($"{GRAPHICS_BUTTON} exists already, kept");
		}

		int retargeted = LocalizationSetup.RetargetToggleDiv(button.gameObject, graphics.gameObject);
		report.AppendLine($"{GRAPHICS_BUTTON}: {retargeted} ToggleDiv call(s) now open {GRAPHICS_CONTENT}");

		if(retargeted == 0)
			report.AppendLine($"WARNING: {GRAPHICS_BUTTON} has no ToggleDiv call: add one to its Event Trigger (Pointer Enter -> OptionsMenu.ToggleDiv, {GRAPHICS_CONTENT})");

		Text buttonText = button.GetComponentInChildren<Text>(true);

		if(buttonText != null){
			buttonText.text = "Graphics";
			LocalizationSetup.MarkChanged(buttonText);
			LocalizationSetup.Bind(buttonText, GRAPHICS_TAB_KEY);
		}

		LocalizationSetup.AddToButtonGroup(tabButtons, button.GetComponent<Button>(), report);
		LocalizationSetup.FitTabButtons(tabButtons, report);

		menu.graphicsTab = graphics.gameObject;
		menu.graphicsButton = button.GetComponent<Button>();
		menu.preset_dropdown = FindChild(graphics, "Preset_dropdown").GetComponent<Dropdown>();
		menu.shadows_dropdown = FindChild(graphics, "Shadows_dropdown").GetComponent<Dropdown>();
		menu.ambientOcclusion_dropdown = FindChild(graphics, "AmbientOcclusion_dropdown").GetComponent<Dropdown>();
		menu.reflections_dropdown = FindChild(graphics, "Reflections_dropdown").GetComponent<Dropdown>();
		menu.fogQuality_dropdown = FindChild(graphics, "FogQuality_dropdown").GetComponent<Dropdown>();
		menu.antiAliasing_dropdown = FindChild(graphics, "AntiAliasing_dropdown").GetComponent<Dropdown>();
		menu.postProcessing_dropdown = FindChild(graphics, "PostProcessing_dropdown").GetComponent<Dropdown>();
		LocalizationSetup.MarkChanged(menu);
		report.AppendLine("OptionsMenu: graphicsTab, graphicsButton and the 7 quality dropdowns wired");

		LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)graphics);
		LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)video);
		return true;
	}

	// A row of the Video tab, or of the Graphics tab next to it
	private static Transform FindTemplate(Transform video, string name){
		Transform found = FindChild(video, name);
		Transform graphics = FindChild(video.parent, GRAPHICS_CONTENT);

		if(found == null && graphics != null)
			found = FindChild(graphics, name);

		return found;
	}

	// A direct child by name, compared trimmed (one row is named "grassShadow_label ")
	private static Transform FindChild(Transform parent, string name){
		foreach(Transform child in parent){
			if(child.name.Trim() == name)
				return child;
		}

		return null;
	}

	private static bool Build(Scene scene, StringBuilder report){
		OptionsMenu menu = LocalizationSetup.FindInScene<OptionsMenu>(scene);
		Transform content = LocalizationSetup.FindByPath(scene, VIDEO_CONTENT);
		Transform labelTemplate, sliderTemplate, toggleTemplate;
		int sibling = 0;

		if(menu == null){
			report.AppendLine("ERROR: no OptionsMenu in the Menu scene");
			return false;
		}
		if(content == null){
			report.AppendLine($"ERROR: {VIDEO_CONTENT} was not found: it was renamed or moved, so update VideoTabSetup");
			return false;
		}

		// particles_toggle is in the Graphics tab once Build Graphics Tab has run, so the templates are looked for in both tabs
		labelTemplate = FindTemplate(content, LABEL_TO_CLONE);
		sliderTemplate = FindTemplate(content, SLIDER_TO_CLONE);
		toggleTemplate = FindTemplate(content, TOGGLE_TO_CLONE);

		if(labelTemplate == null || labelTemplate.GetComponent<Text>() == null || sliderTemplate == null || sliderTemplate.GetComponent<Slider>() == null || toggleTemplate == null || toggleTemplate.GetComponent<Toggle>() == null){
			report.AppendLine($"ERROR: the Video and Graphics tabs have no {LABEL_TO_CLONE} (Text), {SLIDER_TO_CLONE} (Slider) or {TOGGLE_TO_CLONE} (Toggle) to copy: they were renamed, so update VideoTabSetup");
			return false;
		}

		foreach(var row in ROWS){
			Text label = MakeLabel(content, labelTemplate, row.name + "_label", row.text, row.key, report);
			Component control;

			label.transform.SetSiblingIndex(sibling++);

			switch(row.control){
				case Control.DROPDOWN:
					control = MakeDropdown(content, row.name + "_dropdown", label, menu, report);
					break;
				case Control.TOGGLE:
					control = MakeToggle(content, toggleTemplate, row.name + "_toggle", report);
					break;
				default:
					control = MakeSlider(content, sliderTemplate, row.name + "_slider", report);
					break;
			}

			control.transform.SetSiblingIndex(sibling++);
		}

		menu.windowMode_dropdown = content.Find("WindowMode_dropdown").GetComponent<Dropdown>();
		menu.resolution_dropdown = content.Find("Resolution_dropdown").GetComponent<Dropdown>();
		menu.vsync_toggle = content.Find("VSync_toggle").GetComponent<Toggle>();
		menu.fpsCap_dropdown = content.Find("FPSCap_dropdown").GetComponent<Dropdown>();
		menu.brightness_slider = content.Find("Brightness_slider").GetComponent<Slider>();
		LocalizationSetup.MarkChanged(menu);
		report.AppendLine("OptionsMenu: windowMode_dropdown, resolution_dropdown, vsync_toggle, fpsCap_dropdown and brightness_slider wired");

		LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)content);
		return true;
	}

	private static Text MakeLabel(Transform content, Transform template, string name, string text, string key, StringBuilder report){
		Transform existing = content.Find(name);
		Text label;

		if(existing == null){
			existing = UnityEngine.Object.Instantiate(template.gameObject, content).transform;
			existing.name = name;
			report.AppendLine($"Made {name} from {template.name}");
		}

		label = existing.GetComponent<Text>();
		label.text = text;
		LocalizationSetup.MarkChanged(label);
		LocalizationSetup.Bind(label, key);
		return label;
	}

	private static Dropdown MakeDropdown(Transform content, string name, Text label, OptionsMenu menu, StringBuilder report){
		Transform existing = content.Find(name);
		Dropdown dropdown;

		if(existing == null){
			dropdown = LocalizationSetup.CreateDropdown(content, name);
			report.AppendLine($"Made {name}");
		}
		else{
			dropdown = existing.GetComponent<Dropdown>();
		}

		LocalizationSetup.StyleDropdown(dropdown, label, menu);
		return dropdown;
	}

	private static Toggle MakeToggle(Transform content, Transform template, string name, StringBuilder report){
		Transform existing = content.Find(name);
		Toggle toggle;

		if(existing == null){
			existing = UnityEngine.Object.Instantiate(template.gameObject, content).transform;
			existing.name = name;
			report.AppendLine($"Made {name} from {template.name}");
		}

		toggle = existing.GetComponent<Toggle>();
		toggle.SetIsOnWithoutNotify(true);
		report.AppendLine($"{name}: {RemoveCalls(toggle.onValueChanged, typeof(OptionsMenu))} copied OptionsMenu event(s) removed");
		LocalizationSetup.MarkChanged(toggle);
		return toggle;
	}

	private static Slider MakeSlider(Transform content, Transform template, string name, StringBuilder report){
		Transform existing = content.Find(name);
		Slider slider;

		if(existing == null){
			existing = UnityEngine.Object.Instantiate(template.gameObject, content).transform;
			existing.name = name;
			report.AppendLine($"Made {name} from {template.name}");
		}

		slider = existing.GetComponent<Slider>();
		slider.wholeNumbers = true;
		slider.minValue = BRIGHTNESS_MIN;
		slider.maxValue = BRIGHTNESS_MAX;
		slider.SetValueWithoutNotify(0f);
		// The copy's UIEventsHandler still holds UpdateFOV: the slider's own calls to it are removed, the component stays (it is unused)
		report.AppendLine($"{name}: {RemoveCalls(slider.onValueChanged, typeof(UIEventsHandler)) + RemoveCalls(slider.onValueChanged, typeof(OptionsMenu))} copied event(s) removed");
		LocalizationSetup.MarkChanged(slider);
		return slider;
	}

	// Removes the event's persistent calls whose target is of the given type. Returns how many
	private static int RemoveCalls(UnityEventBase unityEvent, Type targetType){
		int removed = 0;

		for(int i = unityEvent.GetPersistentEventCount() - 1; i >= 0; i--){
			UnityEngine.Object target = unityEvent.GetPersistentTarget(i);

			if(target != null && targetType.IsInstanceOfType(target)){
				UnityEventTools.RemovePersistentListener(unityEvent, i);
				removed++;
			}
		}

		return removed;
	}
}

#endif
