using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Nthplace
{
    // A screen for menus that are not tied to one agent. It has a title, a body,
    // a row of buttons and a line of key hints.
    //
    // It is a screen in the room, like an agent's terminal: it appears where the
    // user is looking when it opens and then stays there. It does not follow the
    // head. (It did at first, and a menu stuck to your face was unpleasant.)
    //
    // The buttons can be pressed by looking and pinching (see Ui), so nothing on
    // a panel needs a remembered key.
    public class ViewPanel : MonoBehaviour
    {
        const float Width = 0.62f;
        const float Height = 0.42f;
        const float Distance = 1.15f;      // metres away, a little nearer than the agents
        const float Drop = 0.05f;          // a little below eye level
        const float Size = 1.5f;           // drawn larger, since it sits further off than it was designed for
        const float Margin = 0.016f;
        const float TitleHeight = 0.04f;
        const float FooterHeight = 0.024f;
        const float ButtonHeight = 0.04f;

        Transform head;
        TextMeshPro title, body, footer;
        Transform buttonRow;
        string buttonKey = "";
        bool place = true;                 // put it where the user is looking, once, on the next frame

        public bool Visible => gameObject.activeSelf;
        // Lines of body text that fit, roughly, for callers that page through text.
        public int Lines => 12;

        public static ViewPanel Create(Material panelMaterial)
        {
            var go = new GameObject("View Panel");
            var panel = go.AddComponent<ViewPanel>();
            panel.Build();
            go.SetActive(false);
            return panel;
        }

        void Build()
        {
            Ui.Panel(transform, Width, Height, Ui.Accent);
            float inner = Width - 2f * Margin;
            float top = Height / 2f - Margin;
            float bottom = -Height / 2f + Margin;
            title = Text("Title", inner, TitleHeight, top - TitleHeight / 2f, 0.19f, TextAlignmentOptions.MidlineLeft, Ui.Accent);
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.fontStyle = FontStyles.Bold;
            footer = Text("Keys", inner, FooterHeight, bottom + FooterHeight / 2f, 0.085f, TextAlignmentOptions.MidlineLeft, Ui.Dim);
            footer.textWrappingMode = TextWrappingModes.NoWrap;
            footer.overflowMode = TextOverflowModes.Ellipsis;
            float bodyHeight = Height - 2f * Margin - TitleHeight - FooterHeight - ButtonHeight - 0.022f;
            body = Text("Body", inner, bodyHeight, top - TitleHeight - 0.006f - bodyHeight / 2f, 0.125f, TextAlignmentOptions.TopLeft, Ui.Text);
            body.overflowMode = TextOverflowModes.Truncate;
            buttonRow = new GameObject("Buttons").transform;
            buttonRow.SetParent(transform, false);
            buttonRow.localPosition = new Vector3(0f, bottom + FooterHeight + 0.008f + ButtonHeight / 2f, -0.003f);
        }

        TextMeshPro Text(string textName, float width, float height, float y, float size, TextAlignmentOptions alignment, Color color)
        {
            var go = new GameObject(textName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, y, -0.002f);
            var text = go.AddComponent<TextMeshPro>();
            text.rectTransform.sizeDelta = new Vector2(width, height);
            text.fontSize = size;
            text.alignment = alignment;
            text.color = color;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.richText = false;
            text.parseCtrlCharacters = false; // "C:\new" is a path, not a line break
            return text;
        }

        public void Show(string titleText, string bodyText, string footerText)
        {
            title.text = Ui.Clean(titleText);
            body.text = Ui.Clean(bodyText);
            footer.text = Ui.Clean(footerText);
            if (!gameObject.activeSelf)
            {
                place = true; // each time it opens, it opens where the user is looking
                gameObject.SetActive(true);
            }
        }

        // The row of buttons under the text. `key` names this set: the row is
        // only rebuilt when the key changes, so this can be called every frame.
        // The last button sits at the right; a label starting with "+" is drawn
        // as the main (green) action and "-" as the refusing (red) one.
        public void SetButtons(string key, string[] labels, Action[] actions)
        {
            if (key == buttonKey) return;
            buttonKey = key;
            for (int i = buttonRow.childCount - 1; i >= 0; i--)
            {
                GameObject child = buttonRow.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            if (labels == null) return;
            int count = Mathf.Min(labels.Length, actions.Length);
            float inner = Width - 2f * Margin, gap = 0.008f;
            float width = Mathf.Min(0.15f, (inner - gap * (count - 1)) / Mathf.Max(1, count));
            float x = -inner / 2f + width / 2f;
            for (int i = 0; i < count; i++)
            {
                string label = labels[i];
                Color? fill = null;
                if (label.StartsWith("+")) { fill = Ui.Good; label = label.Substring(1); }
                else if (label.StartsWith("-")) { fill = Ui.Bad; label = label.Substring(1); }
                bool last = i == count - 1 && count > 1;
                float at = last ? inner / 2f - width / 2f : x;
                Ui.Button(buttonRow, new Vector3(at, 0f, 0f), width, ButtonHeight, label, actions[i], 0.085f, null, fill);
                x += width + gap;
            }
        }

        public void Hide()
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            if (!place) return;
            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
            }
            place = false;
            // Level with the eyes and upright, in the direction the user faces,
            // whatever angle the head is tilted at.
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            Vector3 position = head.position + forward.normalized * Distance + Vector3.down * Drop;
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(position - head.position, Vector3.up)); // panels face -Z
            transform.localScale = Vector3.one * Size;
        }
    }
}
