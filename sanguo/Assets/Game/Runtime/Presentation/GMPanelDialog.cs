#if UNITY_EDITOR || SANGUO_GM
using System;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Sanguo.Presentation
{
    public sealed partial class GMManager
    {
        private bool closeAfterDiscard;
        private GMRegistry.Binding editingBinding;

        private void Back()
        {
            if (dialog != Dialog.None) CancelDialog();
            else if (Dirty) AskDiscard(true);
            else Open = false;
        }

        private void AskDiscard(bool close)
        {
            dialog = Dialog.Discard;
            closeAfterDiscard = close;
        }

        private void CancelDialog()
        {
            HideKeyboard();
            if (dialog == Dialog.Choose) rowsOffset = listPosition;
            dialog = Dialog.None;
            edited = null;
            editingBinding = null;
            inputError = null;
            sliderArea = default;
        }

        private void Search()
        {
            editValue = query;
            dialog = Dialog.Search;
            ShowKeyboard();
        }

        private void StartEdit(GMItem item)
        {
            // The simulation keeps running while the sheet is open. A target may have
            // disappeared between the row being painted and the pointer being released.
            var reason = Reason(item);
            if (reason != null)
            {
                Status = reason;
                return;
            }
            edited = item;
            editingBinding = Find(item);
            editValue = Pending(item) ?? Read(item) ?? "";
            switch (item.type)
            {
                case "Toggle":
                    editValue = editValue == "true" ? "false" : "true";
                    SubmitInput();
                    break;
                case "Button":
                    SubmitInput();
                    break;
                case "Dropdown":
                    listPosition = rowsOffset;
                    rowsOffset = 0;
                    dialog = Dialog.Choose;
                    break;
                default:
                    dialog = Dialog.Edit;
                    if (item.type != "Slider") ShowKeyboard();
                    break;
            }
        }

        private void SubmitInput()
        {
            HideKeyboard();
            if (dialog == Dialog.Search)
            {
                query = editValue.Trim();
                rowsOffset = 0;
                CancelDialog();
                return;
            }
            if (Reason(edited) != null || editingBinding == null || !ReferenceEquals(editingBinding, Find(edited)))
            {
                Status = "操作对象已变化，请重新选择";
                CancelDialog();
                return;
            }
            if (edited.type == "Vector2") editValue = editValue.Replace('，', ',');
            try { GMRegistry.ConvertInput(edited, editValue); }
            catch (Exception e) { inputError = e.Message; return; }
            if (dialog == Dialog.Choose) rowsOffset = listPosition;
            if (edited.confirm && edited.applyMode != "Restart" && dialog != Dialog.Confirm)
            {
                dialog = Dialog.Confirm;
                return;
            }
            if (Execute(edited, editValue))
            {
                Remember(edited, false);
                CancelDialog();
            }
            else if (dialog == Dialog.Edit && Reason(edited) == null) inputError = Status;
            else CancelDialog();
        }

        private void DrawDialog(Rect panel, Rect screen)
        {
            Target(screen, Back);
            Target(panel, () => { });
            float x = panel.x + 14, w = panel.width - 28, y = panel.y + 8;
            string heading = dialog switch
            {
                Dialog.Search => "搜索全部设置",
                Dialog.Discard => "放弃尚未应用的修改？",
                Dialog.Apply => "应用修改并重开战斗？",
                Dialog.Confirm => "确认执行 " + edited.name + "？",
                _ => edited.name
            };
            // Some phone keyboards leave less than three touch rows. Keep the input
            // and both actions reachable even when the title needs to give way.
            if (!EditingText || panel.height >= 158)
            {
                Text(new Rect(x, y, w - 44, 44), heading, Gold, 16, TextAnchor.MiddleLeft);
                Button(new Rect(panel.xMax - 50, y, 44, 44), "×", Back, false, 21);
                y += 50;
            }
            else y = panel.y + 4;
            if (dialog == Dialog.Choose)
            {
                rowsArea = new Rect(x, y, w, Mathf.Max(1, panel.yMax - y - 12));
                BeginClip(rowsArea);
                float line = -rowsOffset;
                foreach (var option in edited.options)
                {
                    Button(new Rect(0, line, w - 6, 46), option.label,
                        () => { editValue = option.value; SubmitInput(); }, option.value == editValue);
                    line += 48;
                }
                EndClip();
                UpdateScroll(line + rowsOffset);
                return;
            }
            string cancel = "取消", submit = "确定";
            Action accept = SubmitInput;
            if (EditingText)
            {
                bool slider = edited != null && edited.type == "Slider";
                bool singleRow = panel.height < 100;
                textRect = new Rect(x, y, singleRow ? w - 104 : w, 44);
                Fill(textRect, Control, 7);
                Target(textRect, ShowKeyboard);
                if (singleRow)
                {
                    Button(new Rect(x + w - 100, y, 48, 44), "取消", Back);
                    Button(new Rect(x + w - 48, y, 48, 44), "确定", SubmitInput, true);
                    return;
                }
                y += 46;
                if (slider && panel.yMax - y >= 104)
                {
                    sliderArea = new Rect(x + 8, y, w - 16, 44);
                    float n = ParseFloat(editValue, 0);
                    float t = Mathf.InverseLerp(ParseFloat(edited.min, 0), ParseFloat(edited.max, 1), n);
                    Fill(new Rect(sliderArea.x, y + 20, sliderArea.width, 4), Control, 2);
                    Fill(new Rect(sliderArea.x, y + 20, t * sliderArea.width, 4), Gold, 2);
                    Fill(new Rect(sliderArea.x + t * sliderArea.width - 8, y + 14, 16, 16), Gold, 8);
                    y += 44;
                }
                string hint = edited?.type switch
                {
                    "Vector2" => "世界坐标 X,Z    例如 327,477",
                    "Slider" when edited.applyMode == "Immediate" => $"范围 {edited.min} 至 {edited.max}，松手即生效",
                    "Slider" or "Number" when edited.min != null => $"范围 {edited.min} 至 {edited.max}",
                    _ => edited == null ? "按名称、模块或配置键查找" : edited.description
                };
                if (panel.yMax - y >= 80)
                {
                    Text(new Rect(x, y, w, 32), inputError ?? hint, inputError == null ? Muted : Gold, 12);
                    y += 32;
                }
                submit = dialog == Dialog.Search ? "搜索" : edited.applyMode == "Restart" ? "暂存" : "提交";
            }
            else
            {
                string note;
                if (dialog == Dialog.Discard)
                {
                    cancel = "继续编辑";
                    submit = "放弃修改";
                    note = "已生效的即时设置会保留。";
                    accept = () => { Discard(); CancelDialog(); if (closeAfterDiscard) Open = false; };
                }
                else if (dialog == Dialog.Apply)
                {
                    submit = "确认重开";
                    note = string.Join("\n", Items.Where(i => Pending(i) != null)
                        .Select(i => $"{i.name}    {Display(i, Read(i))} → {Display(i, Pending(i))}")) +
                        "\n\n重开会清空当前战局和采样记录。";
                    accept = () => { Apply(); CancelDialog(); };
                }
                else
                {
                    note = edited.description ?? "";
                    if (edited.type != "Button")
                    {
                        string targetValue = Display(edited, editValue);
                        if (edited.kind == "Setting") targetValue = Display(edited, Read(edited)) + " → " + targetValue;
                        note = edited.name + "    " + targetValue + "\n" + note;
                    }
                    else if (note.Length == 0)
                        note = edited.module == "battle" ? "当前战局与采样将结束。" : "请确认执行此操作。";
                }
                float height = Mathf.Clamp(panel.yMax - y - 68, 1, 160);
                Text(new Rect(x, y, w, height), note, White, 14, TextAnchor.MiddleLeft, true);
                y += height;
            }
            y = Mathf.Min(panel.yMax - 50, y + 6);
            Button(new Rect(x, y, w * .5f - 4, 44), cancel, Back);
            Button(new Rect(x + w * .5f + 4, y, w * .5f - 4, 44), submit, accept, true);
        }

        private static float ParseFloat(string value, float fallback)
        {
            return float.TryParse(value, NumberStyles.Float, Invariant, out float n) && float.IsFinite(n) ? n : fallback;
        }

        private void SetSlider(float x)
        {
            if (edited?.type != "Slider" || sliderArea.width <= 0) return;
            float min = ParseFloat(edited.min, 0), max = ParseFloat(edited.max, 1);
            float step = ParseFloat(edited.step, edited.valueType == "Int" ? 1 : .01f);
            float value = Mathf.Lerp(min, max, (x - sliderArea.x) / sliderArea.width);
            decimal origin = GMRegistry.DecimalInput(edited.min);
            decimal increment = string.IsNullOrEmpty(edited.step) ? (decimal)step : GMRegistry.DecimalInput(edited.step);
            decimal limit = decimal.Floor((GMRegistry.DecimalInput(edited.max) - origin) / increment);
            decimal ticks = Math.Max(0m, Math.Min(limit, decimal.Round(((decimal)value - origin) / increment)));
            editValue = (origin + ticks * increment).ToString("G29", Invariant);
        }

        private void DrawTextField()
        {
            if (TouchScreenKeyboard.isSupported)
            {
                if (Event.current.type == EventType.Repaint)
                    Text(textRect, editValue, White, 16);
                return;
            }
            editStyle ??= new GUIStyle(GUI.skin.textField)
            {
                font = gmCity.font, fontSize = 16, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(10, 10, 0, 0)
            };
            GUI.SetNextControlName("gm-value");
            editValue = GUI.TextField(textRect, editValue, 128, editStyle);
            if (focusField && Event.current.type == EventType.Repaint)
            {
                GUI.FocusControl("gm-value");
                focusField = false;
            }
        }
    }
}
#endif
