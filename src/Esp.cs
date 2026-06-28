using System.Collections.Generic;
using UnityEngine;

namespace Prototype
{
    /// <summary>
    /// World-space ESP labels drawn in OnGUI. Reads only your own client's object lists,
    /// projects them through the local gameplay camera, and labels scrap + enemies.
    /// Purely visual on your screen — nothing is networked.
    /// </summary>
    public class Esp : MonoBehaviour
    {
        private GUIStyle _label;

        private void OnGUI()
        {
            if (!Features.InGame) return;
            if (!Features.ScrapEsp && !Features.EnemyEsp) return;

            var cam = Features.LocalPlayer.gameplayCamera;
            if (cam == null) return;

            if (_label == null)
                _label = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontSize = 11, fontStyle = FontStyle.Bold };

            if (Features.ScrapEsp)
            {
                foreach (var item in Object.FindObjectsOfType<GrabbableObject>())
                {
                    if (item == null || item.isHeld) continue;
                    string name = item.itemProperties != null ? item.itemProperties.itemName : "Item";
                    DrawTag(cam, item.transform.position, $"{name} (${item.scrapValue})", Color.cyan);
                }
            }

            if (Features.EnemyEsp)
            {
                foreach (var enemy in Object.FindObjectsOfType<EnemyAI>())
                {
                    if (enemy == null || enemy.isEnemyDead) continue;
                    string name = enemy.enemyType != null ? enemy.enemyType.enemyName : "Enemy";
                    DrawTag(cam, enemy.transform.position, name, Color.red);
                }
            }
        }

        private void DrawTag(Camera cam, Vector3 worldPos, string text, Color color)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            if (sp.z <= 0) return;                         // behind camera
            float dist = Vector3.Distance(cam.transform.position, worldPos);
            _label.normal.textColor = color;
            float y = Screen.height - sp.y;                // GUI y is top-down
            GUI.Label(new Rect(sp.x - 60, y - 8, 120, 16), $"{text}  {dist:0}m", _label);
        }
    }
}
