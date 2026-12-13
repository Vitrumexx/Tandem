#pragma warning disable 0618
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tandem
{
    internal sealed class TandemWindow : EditorWindow
    {
        [SerializeField] string selectedId;
        [SerializeField] bool showSide;
        [SerializeField] bool showSettings;

        VisualElement tabBar;
        VisualElement body;
        Button changesButton;
        Button settingsButton;
        VisualElement renameRow;
        TextField renameField;
        ScrollView transcript;
        Label liveLabel;
        Label workingLabel;
        VisualElement sidePanel;
        VisualElement changesList;
        VisualElement claimsList;
        VisualElement settingsBox;
        TextField input;
        Button sendButton;
        Button stopButton;
        Label statusLabel;
        Label emptyLabel;

        readonly List<VisualElement> rows = new List<VisualElement>();
        readonly List<int> rowRevs = new List<int>();
        Agent shownAgent;
        int shownAgentVersion = -1;
        int shownManagerVersion = -1;
        int shownJournalVersion = -1;
        int shownOwnershipVersion = -1;
        TranscriptItem firstShown;
        bool stickToBottom = true;
        double lastStatus;

        static bool Dark
        {
            get { return EditorGUIUtility.isProSkin; }
        }

        static Color Shade(float dark, float light)
        {
            float v = Dark ? dark : light;
            return new Color(v, v, v, 1f);
        }

        static Color TextDim
        {
            get { return Dark ? new Color(0.62f, 0.62f, 0.62f) : new Color(0.38f, 0.38f, 0.38f); }
        }

        [MenuItem("Window/Tandem")]
        static void Open()
        {
            var window = GetWindow<TandemWindow>();
            window.titleContent = new GUIContent("Tandem");
            window.minSize = new Vector2(360, 300);
            if (!window.docked && window.position.width < 440)
            {
                Rect rect = window.position;
                rect.width = 480;
                rect.height = Mathf.Max(rect.height, 600);
                window.position = rect;
            }
            window.Show();
        }

        Agent Selected
        {
            get
            {
                Agent agent = AgentManager.Get(selectedId);
                if (agent == null && AgentManager.All.Count > 0)
                {
                    agent = AgentManager.All[0];
                    selectedId = agent.S.id;
                }
                return agent;
            }
        }

        void CreateGUI()
        {
            titleContent = new GUIContent("Tandem");
            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;

            tabBar = new VisualElement();
            tabBar.style.flexDirection = FlexDirection.Row;
            tabBar.style.flexWrap = Wrap.Wrap;
            tabBar.style.flexShrink = 0;
            tabBar.style.paddingLeft = 4;
            tabBar.style.paddingRight = 4;
            tabBar.style.paddingTop = 4;
            tabBar.style.backgroundColor = Shade(0.17f, 0.80f);
            root.Add(tabBar);

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.flexWrap = Wrap.Wrap;
            header.style.flexShrink = 0;
            header.style.paddingLeft = 2;
            header.style.paddingRight = 4;
            header.style.paddingTop = 2;
            header.style.paddingBottom = 3;
            header.style.backgroundColor = Shade(0.17f, 0.80f);
            root.Add(header);

            header.Add(SmallButton("New chat", "Start a fresh conversation with this agent", () =>
            {
                Agent a = Selected;
                if (a != null) a.NewChat();
            }));
            header.Add(SmallButton("Rename", "Rename this agent", ToggleRename));
            header.Add(SmallButton("Remove", "Remove this agent", RemoveSelected));
            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            header.Add(spacer);
            changesButton = SmallButton("Changes", "Show what agents changed and who owns what", () =>
            {
                showSide = !showSide;
                ApplyLayout();
            });
            header.Add(changesButton);
            settingsButton = SmallButton("Settings", "Tandem settings", () =>
            {
                showSettings = !showSettings;
                ApplyLayout();
            });
            header.Add(settingsButton);

            renameRow = new VisualElement();
            renameRow.style.flexDirection = FlexDirection.Row;
            renameRow.style.flexShrink = 0;
            renameRow.style.paddingLeft = 6;
            renameRow.style.paddingRight = 6;
            renameRow.style.paddingBottom = 4;
            renameRow.style.display = DisplayStyle.None;
            renameField = new TextField();
            renameField.style.flexGrow = 1;
            renameRow.Add(renameField);
            renameRow.Add(SmallButton("OK", "Apply the new name", ApplyRename));
            root.Add(renameRow);

            settingsBox = BuildSettings();
            root.Add(settingsBox);

            body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1;
            body.style.minHeight = 60;
            root.Add(body);

            var chat = new VisualElement();
            chat.style.flexGrow = 1;
            chat.style.flexBasis = 0;
            chat.style.minWidth = 160;
            chat.style.minHeight = 80;
            body.Add(chat);

            transcript = new ScrollView(ScrollViewMode.Vertical);
            transcript.style.flexGrow = 1;
            transcript.contentContainer.style.paddingLeft = 8;
            transcript.contentContainer.style.paddingRight = 8;
            transcript.contentContainer.style.paddingTop = 6;
            transcript.contentContainer.style.paddingBottom = 6;
            transcript.verticalScroller.valueChanged += value =>
            {
                stickToBottom = value >= transcript.verticalScroller.highValue - 24f;
            };
            chat.Add(transcript);

            emptyLabel = new Label("Describe a task for the agent. You can keep working in the editor while it runs.\n\nUse + to add more agents; each one has its own chat and its own list of changes.");
            emptyLabel.style.whiteSpace = WhiteSpace.Normal;
            emptyLabel.style.color = TextDim;
            emptyLabel.style.marginTop = 10;

            liveLabel = MakeText("", false);
            liveLabel.style.display = DisplayStyle.None;
            workingLabel = new Label("");
            workingLabel.style.color = TextDim;
            workingLabel.style.fontSize = 11;
            workingLabel.style.marginTop = 2;
            workingLabel.style.display = DisplayStyle.None;

            sidePanel = new ScrollView(ScrollViewMode.Vertical);
            sidePanel.style.width = 270;
            sidePanel.style.flexShrink = 0;
            sidePanel.style.borderLeftWidth = 1;
            sidePanel.style.borderLeftColor = Shade(0.12f, 0.62f);
            sidePanel.style.backgroundColor = Shade(0.20f, 0.84f);
            body.Add(sidePanel);
            changesList = new VisualElement();
            claimsList = new VisualElement();
            sidePanel.Add(changesList);
            sidePanel.Add(claimsList);

            var inputRow = new VisualElement();
            inputRow.style.flexDirection = FlexDirection.Row;
            inputRow.style.flexShrink = 0;
            inputRow.style.paddingLeft = 6;
            inputRow.style.paddingRight = 6;
            inputRow.style.paddingTop = 4;
            inputRow.style.paddingBottom = 4;
            inputRow.style.borderTopWidth = 1;
            inputRow.style.borderTopColor = Shade(0.12f, 0.62f);
            root.Add(inputRow);

            input = new TextField();
            input.multiline = true;
            input.style.flexGrow = 1;
            input.style.flexShrink = 1;
            input.style.minHeight = 38;
            input.style.maxHeight = 140;
            input.style.whiteSpace = WhiteSpace.Normal;
            input.RegisterCallback<KeyDownEvent>(OnInputKey, TrickleDown.TrickleDown);
            inputRow.Add(input);

            var buttons = new VisualElement();
            buttons.style.flexShrink = 0;
            buttons.style.justifyContent = Justify.FlexEnd;
            inputRow.Add(buttons);
            sendButton = new Button(SendInput) { text = "Send" };
            sendButton.tooltip = "Enter sends, Shift+Enter adds a line";
            stopButton = new Button(() =>
            {
                Agent a = Selected;
                if (a != null) a.Stop();
            }) { text = "Stop" };
            buttons.Add(sendButton);
            buttons.Add(stopButton);

            statusLabel = new Label("");
            statusLabel.style.flexShrink = 0;
            statusLabel.style.fontSize = 10;
            statusLabel.style.color = TextDim;
            statusLabel.style.paddingLeft = 8;
            statusLabel.style.paddingRight = 8;
            statusLabel.style.paddingBottom = 3;
            statusLabel.style.whiteSpace = WhiteSpace.Normal;
            root.Add(statusLabel);

            shownAgent = null;
            shownAgentVersion = -1;
            shownManagerVersion = -1;
            shownJournalVersion = -1;
            shownOwnershipVersion = -1;
            ApplyLayout();
            root.RegisterCallback<GeometryChangedEvent>(e => ApplyResponsive());
            root.schedule.Execute(Refresh).Every(120);
            Refresh();
        }

        static Button SmallButton(string text, string tooltip, Action onClick)
        {
            var button = new Button(onClick) { text = text };
            button.tooltip = tooltip;
            button.style.fontSize = 11;
            button.style.marginLeft = 2;
            button.style.marginRight = 0;
            button.style.paddingLeft = 6;
            button.style.paddingRight = 6;
            button.style.flexShrink = 0;
            button.style.height = 20;
            return button;
        }

        static Label MakeText(string text, bool code)
        {
            var label = new Label(text);
            label.enableRichText = true;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginBottom = 4;
#if UNITY_2022_2_OR_NEWER
            label.selection.isSelectable = true;
#endif
            if (code)
            {
                label.style.backgroundColor = Shade(0.13f, 0.90f);
                label.style.paddingLeft = 6;
                label.style.paddingRight = 6;
                label.style.paddingTop = 4;
                label.style.paddingBottom = 4;
                label.style.borderTopLeftRadius = 4;
                label.style.borderTopRightRadius = 4;
                label.style.borderBottomLeftRadius = 4;
                label.style.borderBottomRightRadius = 4;
                label.style.fontSize = 11;
            }
            return label;
        }

        void ApplyLayout()
        {
            if (sidePanel == null) return;
            sidePanel.style.display = showSide ? DisplayStyle.Flex : DisplayStyle.None;
            settingsBox.style.display = showSettings ? DisplayStyle.Flex : DisplayStyle.None;
            Highlight(changesButton, showSide);
            Highlight(settingsButton, showSettings);
            shownJournalVersion = -1;
            shownOwnershipVersion = -1;
            ApplyResponsive();
        }

        static void Highlight(Button button, bool active)
        {
            if (button == null) return;
            if (active)
            {
                button.style.backgroundColor = Dark ? new Color(0.24f, 0.37f, 0.58f) : new Color(0.55f, 0.72f, 0.95f);
                button.style.unityFontStyleAndWeight = FontStyle.Bold;
            }
            else
            {
                button.style.backgroundColor = new StyleColor(StyleKeyword.Null);
                button.style.unityFontStyleAndWeight = FontStyle.Normal;
            }
        }

        void ApplyResponsive()
        {
            if (body == null || sidePanel == null) return;
            float width = rootVisualElement.resolvedStyle.width;
            bool narrow = float.IsNaN(width) || width < 600;
            body.style.flexDirection = narrow ? FlexDirection.Column : FlexDirection.Row;
            if (narrow)
            {
                sidePanel.style.width = new StyleLength(StyleKeyword.Auto);
                sidePanel.style.height = new Length(45, LengthUnit.Percent);
                sidePanel.style.borderLeftWidth = 0;
                sidePanel.style.borderTopWidth = 1;
                sidePanel.style.borderTopColor = Shade(0.12f, 0.62f);
            }
            else
            {
                sidePanel.style.width = 270;
                sidePanel.style.height = new StyleLength(StyleKeyword.Auto);
                sidePanel.style.borderLeftWidth = 1;
                sidePanel.style.borderTopWidth = 0;
            }
        }

        void ToggleRename()
        {
            Agent a = Selected;
            if (a == null) return;
            bool visible = renameRow.style.display == DisplayStyle.Flex;
            renameRow.style.display = visible ? DisplayStyle.None : DisplayStyle.Flex;
            if (!visible)
            {
                renameField.SetValueWithoutNotify(a.S.name);
                renameField.Focus();
            }
        }

        void ApplyRename()
        {
            Agent a = Selected;
            if (a != null) AgentManager.Rename(a, renameField.value);
            renameRow.style.display = DisplayStyle.None;
        }

        void RemoveSelected()
        {
            Agent a = Selected;
            if (a == null) return;
            if (!EditorUtility.DisplayDialog("Remove agent", "Remove \"" + a.S.name + "\" and its chat history? Its changes in the project stay as they are.", "Remove", "Cancel")) return;
            AgentManager.Remove(a);
            selectedId = null;
        }

        void OnInputKey(KeyDownEvent evt)
        {
            bool enter = evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter || evt.character == '\n';
            if (!enter || evt.shiftKey || evt.altKey) return;
            evt.StopImmediatePropagation();
#if !UNITY_2023_2_OR_NEWER
            evt.PreventDefault();
#endif
            if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) SendInput();
        }

        void SendInput()
        {
            string text = (input.value ?? "").Trim();
            if (text.Length == 0) return;
            Agent agent = Selected;
            if (agent == null)
            {
                agent = AgentManager.Create(null);
                selectedId = agent.S.id;
            }
            agent.Send(text);
            input.SetValueWithoutNotify("");
            rootVisualElement.schedule.Execute(() => input.SetValueWithoutNotify("")).ExecuteLater(30);
            stickToBottom = true;
        }

        VisualElement BuildSettings()
        {
            var box = new VisualElement();
            box.style.flexShrink = 0;
            box.style.paddingLeft = 8;
            box.style.paddingRight = 8;
            box.style.paddingTop = 6;
            box.style.paddingBottom = 6;
            box.style.backgroundColor = Shade(0.20f, 0.84f);
            box.style.borderBottomWidth = 1;
            box.style.borderBottomColor = Shade(0.12f, 0.62f);

            var pathField = new TextField("Claude Code path") { value = TandemSettings.ClaudePath };
            pathField.tooltip = "Leave empty to find the claude executable automatically";
            pathField.isDelayed = true;
            pathField.RegisterValueChangedCallback(e => TandemSettings.ClaudePath = e.newValue);
            box.Add(pathField);

            var modelField = new TextField("Model") { value = TandemSettings.Model };
            modelField.tooltip = "Optional model alias or name passed to Claude Code, for example sonnet or opus. Empty uses your default.";
            modelField.isDelayed = true;
            modelField.RegisterValueChangedCallback(e => TandemSettings.Model = e.newValue.Trim());
            box.Add(modelField);

            var claimField = new TextField("Keep my edits protected (s)") { value = TandemSettings.HumanClaimSeconds.ToString() };
            claimField.tooltip = "How long an object or file you edited stays off limits for agents";
            claimField.isDelayed = true;
            claimField.RegisterValueChangedCallback(e =>
            {
                int seconds;
                if (int.TryParse(e.newValue, out seconds)) TandemSettings.HumanClaimSeconds = seconds;
                claimField.SetValueWithoutNotify(TandemSettings.HumanClaimSeconds.ToString());
            });
            box.Add(claimField);

            var portField = new TextField("Bridge port") { value = TandemSettings.Port.ToString() };
            portField.tooltip = "Local port of the editor bridge. Applied the next time the bridge starts.";
            portField.isDelayed = true;
            portField.RegisterValueChangedCallback(e =>
            {
                int port;
                if (int.TryParse(e.newValue, out port)) TandemSettings.Port = port;
                portField.SetValueWithoutNotify(TandemSettings.Port.ToString());
            });
            box.Add(portField);

            box.Add(MakeToggle("Selected objects are off limits for agents", TandemSettings.SelectionClaims, v => TandemSettings.SelectionClaims = v));
            box.Add(MakeToggle("Agents may edit project files", TandemSettings.AllowFileEdits, v => TandemSettings.AllowFileEdits = v));
            box.Add(MakeToggle("Agents may save scenes", TandemSettings.AllowSceneSave, v => TandemSettings.AllowSceneSave = v));
            Toggle shell = MakeToggle("Agents may run shell commands", TandemSettings.AllowShell, v => TandemSettings.AllowShell = v);
            shell.tooltip = "Shell commands are not covered by file protection. Leave off unless you need it.";
            box.Add(shell);
            return box;
        }

        static Toggle MakeToggle(string label, bool value, Action<bool> onChange)
        {
            var toggle = new Toggle { text = label, value = value };
            toggle.RegisterValueChangedCallback(e => onChange(e.newValue));
            return toggle;
        }

        void Refresh()
        {
            if (tabBar == null) return;
            if (shownManagerVersion != AgentManager.Version)
            {
                shownManagerVersion = AgentManager.Version;
                RebuildTabs();
            }

            Agent agent = Selected;
            if (agent != shownAgent)
            {
                shownAgent = agent;
                shownAgentVersion = -1;
                ClearRows();
                shownJournalVersion = -1;
                RebuildTabs();
            }

            if (agent == null)
            {
                if (emptyLabel.parent == null)
                {
                    ClearRows();
                    transcript.Add(emptyLabel);
                }
            }
            else if (shownAgentVersion != agent.Version)
            {
                shownAgentVersion = agent.Version;
                SyncRows(agent);
            }

            bool running = agent != null && agent.S.running;
            stopButton.SetEnabled(running);

            if (showSide)
            {
                if (shownJournalVersion != Journal.Version)
                {
                    shownJournalVersion = Journal.Version;
                    RebuildChanges(agent);
                }
                if (shownOwnershipVersion != Ownership.Version)
                {
                    shownOwnershipVersion = Ownership.Version;
                    RebuildClaims();
                }
            }

            double now = EditorApplication.timeSinceStartup;
            if (now - lastStatus > 0.5)
            {
                lastStatus = now;
                UpdateStatus(agent);
            }
        }

        void RebuildTabs()
        {
            tabBar.Clear();
            Agent selected = Selected;
            foreach (Agent agent in AgentManager.All)
            {
                Agent captured = agent;
                var tab = new Button(() =>
                {
                    selectedId = captured.S.id;
                    stickToBottom = true;
                    renameRow.style.display = DisplayStyle.None;
                }) { text = (agent.S.running ? "● " : "") + agent.S.name };
                tab.style.fontSize = 11;
                tab.style.height = 20;
                tab.style.marginLeft = 0;
                tab.style.marginRight = 2;
                tab.style.marginBottom = 2;
                tab.style.flexShrink = 0;
                tab.style.paddingLeft = 8;
                tab.style.paddingRight = 8;
                if (agent == selected)
                {
                    tab.style.unityFontStyleAndWeight = FontStyle.Bold;
                    tab.style.backgroundColor = Dark ? new Color(0.24f, 0.37f, 0.58f) : new Color(0.55f, 0.72f, 0.95f);
                }
                tabBar.Add(tab);
            }
            var add = SmallButton("+", "Add another agent", () =>
            {
                Agent created = AgentManager.Create(null);
                selectedId = created.S.id;
                stickToBottom = true;
            });
            add.style.marginLeft = 0;
            add.style.marginBottom = 2;
            tabBar.Add(add);
        }

        void ClearRows()
        {
            transcript.Clear();
            rows.Clear();
            rowRevs.Clear();
            firstShown = null;
        }

        void SyncRows(Agent agent)
        {
            List<TranscriptItem> items = agent.S.transcript;
            TranscriptItem first = items.Count > 0 ? items[0] : null;
            if (first != firstShown || items.Count < rows.Count || emptyLabel.parent != null) ClearRows();
            firstShown = first;

            if (liveLabel.parent != null) liveLabel.RemoveFromHierarchy();
            if (workingLabel.parent != null) workingLabel.RemoveFromHierarchy();

            if (items.Count == 0)
            {
                transcript.Add(emptyLabel);
            }

            for (int i = 0; i < items.Count; i++)
            {
                TranscriptItem item = items[i];
                if (i < rows.Count)
                {
                    if (rowRevs[i] == item.rev) continue;
                    VisualElement replacement = BuildRow(item);
                    int index = transcript.IndexOf(rows[i]);
                    transcript.Insert(index, replacement);
                    rows[i].RemoveFromHierarchy();
                    rows[i] = replacement;
                    rowRevs[i] = item.rev;
                }
                else
                {
                    VisualElement row = BuildRow(item);
                    transcript.Add(row);
                    rows.Add(row);
                    rowRevs.Add(item.rev);
                }
            }

            if (!string.IsNullOrEmpty(agent.Live))
            {
                liveLabel.text = RichText.Escape(agent.Live);
                liveLabel.style.display = DisplayStyle.Flex;
                transcript.Add(liveLabel);
            }
            if (agent.S.running)
            {
                workingLabel.text = "Working...";
                workingLabel.style.display = DisplayStyle.Flex;
                transcript.Add(workingLabel);
            }
            else if (agent.S.queue.Count > 0)
            {
                workingLabel.text = "Starting...";
                workingLabel.style.display = DisplayStyle.Flex;
                transcript.Add(workingLabel);
            }

            if (stickToBottom)
            {
                transcript.schedule.Execute(() =>
                {
                    transcript.verticalScroller.value = transcript.verticalScroller.highValue;
                }).ExecuteLater(20);
            }
        }

        VisualElement BuildRow(TranscriptItem item)
        {
            switch (item.role)
            {
                case "user":
                {
                    var bubble = new VisualElement();
                    bubble.style.alignSelf = Align.FlexEnd;
                    bubble.style.maxWidth = new Length(88, LengthUnit.Percent);
                    bubble.style.backgroundColor = Dark ? new Color(0.22f, 0.30f, 0.42f) : new Color(0.78f, 0.86f, 0.97f);
                    bubble.style.paddingLeft = 8;
                    bubble.style.paddingRight = 8;
                    bubble.style.paddingTop = 5;
                    bubble.style.paddingBottom = 1;
                    bubble.style.marginTop = 6;
                    bubble.style.marginBottom = 6;
                    bubble.style.borderTopLeftRadius = 6;
                    bubble.style.borderTopRightRadius = 6;
                    bubble.style.borderBottomLeftRadius = 6;
                    bubble.style.borderBottomRightRadius = 6;
                    bubble.Add(MakeText(RichText.Escape(item.text), false));
                    if (item.status == "queued" || item.status == "cancelled")
                    {
                        var note = new Label(item.status);
                        note.style.fontSize = 10;
                        note.style.color = TextDim;
                        note.style.marginBottom = 3;
                        bubble.Add(note);
                    }
                    return bubble;
                }
                case "tool":
                {
                    var row = new VisualElement();
                    row.style.marginBottom = 2;
                    string mark;
                    Color color;
                    switch (item.status)
                    {
                        case "done":
                            mark = "✓";
                            color = new Color(0.40f, 0.72f, 0.42f);
                            break;
                        case "error":
                            mark = "✕";
                            color = new Color(0.86f, 0.38f, 0.36f);
                            break;
                        case "conflict":
                            mark = "⚠";
                            color = new Color(0.90f, 0.62f, 0.22f);
                            break;
                        case "cancelled":
                            mark = "–";
                            color = TextDim;
                            break;
                        default:
                            mark = "…";
                            color = TextDim;
                            break;
                    }
                    string detail = item.text ?? "";
                    string extra = null;
                    int newline = detail.IndexOf('\n');
                    if (newline >= 0)
                    {
                        extra = detail.Substring(newline + 1);
                        detail = detail.Substring(0, newline);
                    }
                    if (detail.Length > 110) detail = detail.Substring(0, 110) + "...";
                    var line = new Label(mark + " " + item.toolName + "  " + detail);
                    line.enableRichText = false;
                    line.style.fontSize = 11;
                    line.style.color = color;
                    line.style.whiteSpace = WhiteSpace.Normal;
                    row.Add(line);
                    if (!string.IsNullOrEmpty(extra))
                    {
                        var more = new Label(extra);
                        more.enableRichText = false;
                        more.style.fontSize = 11;
                        more.style.color = TextDim;
                        more.style.whiteSpace = WhiteSpace.Normal;
                        more.style.marginLeft = 14;
                        row.Add(more);
                    }
                    return row;
                }
                case "error":
                {
                    Label label = MakeText(RichText.Escape(item.text), false);
                    label.style.color = Dark ? new Color(1f, 0.62f, 0.58f) : new Color(0.65f, 0.12f, 0.10f);
                    label.style.backgroundColor = Dark ? new Color(0.30f, 0.14f, 0.14f) : new Color(0.98f, 0.86f, 0.85f);
                    label.style.paddingLeft = 6;
                    label.style.paddingRight = 6;
                    label.style.paddingTop = 4;
                    label.style.paddingBottom = 4;
                    label.style.marginTop = 4;
                    return label;
                }
                case "info":
                {
                    var label = new Label(item.text);
                    label.style.fontSize = 11;
                    label.style.color = TextDim;
                    label.style.whiteSpace = WhiteSpace.Normal;
                    label.style.marginTop = 2;
                    label.style.marginBottom = 4;
                    return label;
                }
                default:
                {
                    var block = new VisualElement();
                    block.style.marginTop = 2;
                    foreach (TextSegment segment in RichText.Split(item.text))
                        block.Add(MakeText(segment.Text, segment.Code));
                    return block;
                }
            }
        }

        static Label SectionTitle(string text)
        {
            var label = new Label(text);
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.marginTop = 8;
            label.style.marginLeft = 8;
            label.style.marginBottom = 4;
            return label;
        }

        static Label Hint(string text)
        {
            var label = new Label(text);
            label.style.fontSize = 11;
            label.style.color = TextDim;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginLeft = 8;
            label.style.marginRight = 8;
            label.style.marginBottom = 4;
            return label;
        }

        static string KindLabel(ChangeKind kind)
        {
            switch (kind)
            {
                case ChangeKind.Created: return "created";
                case ChangeKind.Modified: return "changed";
                case ChangeKind.ComponentModified: return "changed";
                case ChangeKind.ComponentAdded: return "added";
                case ChangeKind.ComponentRemoved: return "removed";
                case ChangeKind.Trashed: return "deleted";
                case ChangeKind.AssetCreated: return "new asset";
                case ChangeKind.FileWritten: return "file";
            }
            return "";
        }

        void RebuildChanges(Agent agent)
        {
            changesList.Clear();
            if (agent == null)
            {
                changesList.Add(SectionTitle("Changes"));
                changesList.Add(Hint("No agent yet."));
                return;
            }
            string agentId = agent.S.id;
            changesList.Add(SectionTitle("Changes by " + agent.S.name));
            List<ChangeEntry> entries = Journal.Entries(agentId);
            if (entries.Count == 0)
            {
                changesList.Add(Hint("Nothing yet. Everything this agent creates, changes or deletes is listed here and can be reverted without touching your own edits."));
                return;
            }

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.marginLeft = 6;
            actions.style.marginBottom = 4;
            actions.Add(SmallButton("Revert all", "Undo everything this agent did, except what you changed afterwards", () =>
            {
                string summary = Journal.RevertAll(agentId, -1);
                ShowNotification(new GUIContent(summary));
            }));
            actions.Add(SmallButton("Keep all", "Accept the changes and clear this list. Deleted objects are removed for good.", () =>
            {
                Journal.Accept(agentId);
            }));
            changesList.Add(actions);

            int shown = 0;
            for (int i = entries.Count - 1; i >= 0 && shown < 150; i--, shown++)
            {
                ChangeEntry entry = entries[i];
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginLeft = 8;
                row.style.marginRight = 4;
                row.style.marginBottom = 1;

                string text = KindLabel(entry.kind) + ": " + entry.label;
                if (!string.IsNullOrEmpty(entry.note)) text += " (" + entry.note + ")";
                var label = new Label(text);
                label.style.flexGrow = 1;
                label.style.flexShrink = 1;
                label.style.fontSize = 11;
                label.style.whiteSpace = WhiteSpace.Normal;
                if (entry.reverted) label.style.color = TextDim;
                row.Add(label);

                if (!entry.reverted)
                {
                    ChangeEntry captured = entry;
                    row.Add(SmallButton("Revert", "Undo just this change", () =>
                    {
                        string result = Journal.Revert(captured);
                        ShowNotification(new GUIContent(result));
                    }));
                }
                changesList.Add(row);
            }
        }

        void RebuildClaims()
        {
            claimsList.Clear();
            claimsList.Add(SectionTitle("Owned right now"));
            List<ClaimInfo> claims = Ownership.Snapshot();
            if (claims.Count == 0)
            {
                claimsList.Add(Hint("Nothing. Objects you select or edit and files you save become yours for a while; agents skip them and tell you."));
                return;
            }
            foreach (ClaimInfo claim in claims)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginLeft = 8;
                row.style.marginRight = 4;
                row.style.marginBottom = 1;
                string who = claim.owner == Actors.Human ? "you" : AgentManager.NameOf(claim.owner);
                string text = who + ": " + claim.label + " (" + claim.reason + ")";
                var label = new Label(text);
                label.style.flexGrow = 1;
                label.style.flexShrink = 1;
                label.style.fontSize = 11;
                label.style.whiteSpace = WhiteSpace.Normal;
                row.Add(label);
                if (claim.owner == Actors.Human && claim.reason != "selected")
                {
                    ClaimInfo captured = claim;
                    row.Add(SmallButton("Release", "Let agents work on it again", () =>
                    {
                        if (captured.isFile) Ownership.ReleaseFile(captured.path);
                        else Ownership.ReleaseObject(captured.objectId);
                    }));
                }
                claimsList.Add(row);
            }
        }

        void UpdateStatus(Agent agent)
        {
            string claude = ClaudeLocator.Find();
            string text = claude != null ? "Claude Code: found" : "Claude Code: NOT FOUND (see Settings)";
            text += BridgeServer.Running ? "  |  bridge: 127.0.0.1:" + BridgeServer.Port : "  |  bridge: idle";
            if (agent != null)
            {
                if (!string.IsNullOrEmpty(agent.S.model)) text += "  |  " + agent.S.model;
                if (agent.S.queue.Count > 0) text += "  |  queued: " + agent.S.queue.Count;
            }
            int busy = 0;
            foreach (Agent a in AgentManager.All) if (a.S.running) busy++;
            if (busy > 0) text += "  |  agents working: " + busy;
            statusLabel.text = text;
            if (shownOwnershipVersion >= 0 && showSide) shownOwnershipVersion = -1;
        }
    }
}
