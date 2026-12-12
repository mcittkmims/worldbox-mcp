using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WorldBoxMcp
{
    // Finds the clickable parts of the game's interface (toolbar buttons, trait icons, tabs, window buttons)
    // and where they are on screen, so the real mouse can be sent to them.
    public static class UiTools
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        public static void Register()
        {
            Registry.Add("ui_elements", "List what can be clicked in the game's interface right now (toolbar buttons, tabs, and the buttons and trait or item icons of the open window), each with a name and its place on screen. Use the 'id' with real_input steps click_ui / move_ui to click it with the real mouse. Things scrolled out of view are listed with clickable=false.", false, a => List(Args.Str(a, "contains"), Args.Str(a, "id"), Args.Int(a, "limit", 80), Args.Bool(a, "only_clickable", true)),
                P.Str("contains", "Only elements whose id, name, text or path contains this."), P.Str("id", "Only the element with exactly this id."),
                P.Int("limit", "Max elements (default 80)."), P.Bool("only_clickable", "Leave out elements that are covered or off screen (default true)."));
        }

        // What the element stands for in the game: a trait, item or gene id, a power id, or else its object name.
        static string AssetId(Component c, out string kind, out bool locked)
        {
            kind = null; locked = false;
            for (Transform t = c.transform; t != null && t != c.transform.parent?.parent; t = t.parent)
            {
                foreach (MonoBehaviour m in t.GetComponents<MonoBehaviour>())
                {
                    if (m == null) continue;
                    Type type = m.GetType();
                    foreach (string field in new[] { "augmentation_asset", "godPower" })
                    {
                        FieldInfo f = type.GetField(field, Any);
                        object v = f != null ? f.GetValue(m) : null;
                        var asset = v as Asset;
                        if (asset != null)
                        {
                            kind = type.Name;
                            // The game only lets a player click traits and items they have unlocked.
                            MethodInfo available = asset.GetType().GetMethod("isAvailable", Any, null, Type.EmptyTypes, null);
                            if (field == "augmentation_asset" && available != null) locked = !(bool)available.Invoke(asset, null);
                            return asset.id;
                        }
                    }
                }
                if (t == c.transform.parent) break;
            }
            return null;
        }

        static string Path(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 4; i++, t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts.ToArray());
        }

        static JToken List(string contains, string id, int limit, bool onlyClickable)
        {
            if (EventSystem.current == null) throw new InvalidOperationException("the interface is not ready");
            var found = new JArray();
            var hits = new List<RaycastResult>();
            int total = 0;
            foreach (Selectable s in Selectable.allSelectablesArray)
            {
                if (s == null || !s.isActiveAndEnabled || !s.IsInteractable()) continue;
                var rect = s.transform as RectTransform;
                if (rect == null) continue;
                Canvas canvas = s.GetComponentInParent<Canvas>();
                if (canvas == null || !canvas.enabled) continue;
                Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, rect.TransformPoint(rect.rect.center));
                string kind; bool locked;
                string asset = AssetId(s, out kind, out locked);
                string eid = asset ?? s.gameObject.name;
                Text label = s.GetComponentInChildren<Text>();
                string text = label != null ? label.text : null;
                string path = Path(s.transform);
                if (id != null && eid != id) continue;
                if (contains != null && (eid + " " + text + " " + path).IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool on = p.x >= 0 && p.y >= 0 && p.x < Screen.width && p.y < Screen.height;
                bool clickable = false;
                if (on)
                {
                    hits.Clear();
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = p }, hits);
                    clickable = hits.Count > 0 && (hits[0].gameObject.transform == s.transform || hits[0].gameObject.transform.IsChildOf(s.transform));
                }
                if (onlyClickable && !clickable) continue;
                total++;
                if (found.Count >= limit) continue;
                var o = new JObject { ["id"] = eid, ["px"] = Math.Round(p.x, 1), ["py"] = Math.Round(Screen.height - p.y, 1), ["clickable"] = clickable, ["path"] = path };
                if (kind != null) o["kind"] = kind;
                if (locked) o["locked"] = true;   // shown as a silhouette; clicking it only shows how to unlock it
                if (!string.IsNullOrEmpty(text)) o["text"] = text.Length > 60 ? text.Substring(0, 60) : text;
                found.Add(o);
            }
            ScrollWindow w = ScrollWindow.isWindowActive() ? ScrollWindow.getCurrentWindow() : null;
            return new JObject { ["open_window"] = w != null ? w.screen_id : null, ["total"] = total, ["screen_width"] = Screen.width, ["screen_height"] = Screen.height, ["focused"] = Application.isFocused, ["elements"] = found };
        }
    }
}
