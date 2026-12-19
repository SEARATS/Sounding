// Sounding · Native window hosting
//
// Purpose
//   Keep the same panel model across scene changes and transfers between Noesis hosts.
// Responsibilities
//   Own the three views, route events by painted identity, and recover placement after display changes.
// Threading and performance
//   Resolve visual objects on the game thread. Keep queued commands independent of native wrapper lifetimes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using BepInEx.Configuration;
using Noesis;
using SeapowerUI;
using UnityEngine;
using UnityEngine.SceneManagement;
using Window = SeapowerUI.Window;
using global::UI;

namespace Sounding
{
    // Only the three owned entries are ever added or removed. A scene can replace the host
    // without replacing the session or the review selection.
    internal sealed class NativeWindows : IDisposable
    {
        private readonly ViewPlacement panelPlacement, overlayPlacement, indicatorPlacement;
        private readonly Action<ViewCommand, Guid> queue;
        private readonly PlacementOwners owners = new PlacementOwners();
        private WindowHost? host;
        private Scene scene;
        private int monitors;
        private bool recover, wasInMission;

        // A Unity scene can destroy its Noesis tree without individual Unloaded
        // events. Never ask those wrappers for IsLoaded, children, or position.
        /// <summary>Forgets visuals from the departing scene before any later refresh can inspect them.</summary>
        private void SceneUnloaded(Scene unloaded)
        {
            if (unloaded == scene) Abandon();
        }

        /// <summary>Retires the current surfaces and drops host references without traversing native objects.</summary>
        internal void Abandon()
        {
            Current(panel)?.Abandon();
            Current(overlay)?.Abandon();
            Current(indicator)?.Abandon();
            panel = overlay = indicator = null;
            host = null;
            fallback = null;
        }

        private Grid? fallback;
        private Surface? panel, overlay, indicator;

        /// <summary>Binds per-view positions and monitors scene unloads for the lifetime of this host adapter.</summary>
        internal NativeWindows(ConfigFile config, Action<ViewCommand, Guid> queue)
        {
            panelPlacement = new ViewPlacement(config, CaptureView.Panel);
            overlayPlacement = new ViewPlacement(config, CaptureView.Overlay);
            indicatorPlacement = new ViewPlacement(config, CaptureView.Indicator);
            this.queue = queue;
            SceneManager.sceneUnloaded += SceneUnloaded;
        }

        internal bool Editing => Current(panel)?.Editing == true;
        internal string? PaintedPhase => Current(panel)?.PaintedPhase;
        /// <summary>Returns the phase or bookmark ID painted for the requested control.</summary>
        internal string? ReviewTarget(ViewCommand action) => Current(panel)?.ReviewTargets[(int)action];
        /// <summary>Collects pending field changes from the current panel even between paints.</summary>
        internal void ReadEdits(CapturePanel model, CaptureSession session) =>
            Current(panel)?.ReadEdits(model, session);

        /// <summary>Reconciles the requested views with the current game or menu host.</summary>
        /// <param name="model">Persistent panel state shared by the original and replacement visuals.</param>
        /// <param name="session">Recorder supplying identity and measurements on the game thread.</param>
        /// <param name="due">Complete set of visible views for this refresh. Omitted surfaces may be removed.</param>
        /// <remarks>
        /// Call only on a due refresh. Missing hosts defer drawing. Template or host failures propagate
        /// to the plugin for cleanup and retry. A display loss can return transferred views together.
        /// </remarks>
        internal void Paint(CapturePanel model, CaptureSession session, CaptureView due)
        {
            var next = WindowHostManager.InstanceExists(false) ? WindowHostManager.Instance.CurrentHost : null;
            if (next?.AssociatedObject is FrameworkElement element ? !element.IsLoaded : true) next = null;
            if (next != host || (fallback != null && !fallback.IsLoaded)) Hide();
            if (host == null && fallback == null) scene = SceneManager.GetActiveScene();
            host = next;
            // Pause and after-action menus have their own hosts. Do not copy
            // mission windows onto their controls or persist menu coordinates.
            bool inMission = host?.AssociatedObject is MainGameView;
            if (!inMission && wasInMission)
            {
                wasInMission = false;
                model.LeaveMission(session);
                due &= CaptureView.Indicator;
                if (due == CaptureView.None) return;
            }
            wasInMission = inMission;

            if (host == null && fallback == null)
            {
                // Menu screens can have a Noesis view without the mission window host.
                foreach (var view in UnityEngine.Object.FindObjectsByType<NoesisView>(FindObjectsSortMode.None))
                {
                    if (!view.isActiveAndEnabled || view.Content == null || !view.Content.IsLoaded) continue;
                    fallback = FirstGrid(view.Content, 0);
                    if (fallback != null) break;
                }
                if (fallback == null) return;
            }

            var bounds = host?.AssociatedObject as FrameworkElement ?? fallback!;
            // The pop-out host can outlive its destination. Restore all transferred
            // views together on removal, leaving the model and selected frame alone.
            panel = Current(panel);
            overlay = Current(overlay);
            indicator = Current(indicator);
            bool popped = IsAway(panel) || IsAway(overlay) || IsAway(indicator);
            if (popped)
            {
                int count = Desktop.MonitorCount();
                if (count > 0 && count < monitors) recover = true;
                monitors = count;
            }
            else monitors = 0;

            Sync(ref indicator, CaptureView.Indicator, indicatorPlacement);
            Sync(ref overlay, CaptureView.Overlay, overlayPlacement);
            Sync(ref panel, CaptureView.Panel, panelPlacement);
            recover = false;
            if (indicator?.Detached == false)
                indicator.Label("Recording", CapturePanel.IndicatorLabel(session));
            if (overlay?.Detached == false) ViewContent.Overlay(overlay, model);
            if (panel?.Detached == false)
            {
                panel.SetFields(model);
                ViewContent.Panel(panel, model, session);
            }

            bool IsAway(Surface? entry) => host != null && entry != null &&
                !host.Windows.Contains(entry.Item);

            void Sync(ref Surface? surface, CaptureView view, ViewPlacement placement)
            {
                bool visible = (due & view) != 0;
                // A refresh can land between removal and the destination's layout
                // pass. Do not paint the retired tree or replace its host item.
                if (surface?.Detached == true && surface.Item is HostItem &&
                    surface.Transfer.Wait(visible, recover)) return;
                bool home = recover || surface?.Detached == true;
                if (!visible || surface?.Detached == true || (recover && IsAway(surface))) Remove(ref surface);
                if (!visible) return;
                if (surface == null)
                {
                    surface = new Surface(view, placement, queue, owners);
                    surface.InitializePosition(bounds);
                    if (view == CaptureView.Panel) surface.SetFields(model);
                    if (host != null)
                    {
                        // Supply an item and template to both hosts. A raw UIElement is
                        // inserted directly and has no content presenter for Pop-Out to find.
                        if (owners.PopOut && bounds is MainGameView)
                            surface.PrepareHostItem(bounds, model, host.Windows);
                        if (!home && surface.Item is HostItem && Desktop.MonitorCount() > 1)
                            WindowHostCommands.OpenWindowCommand.Execute(surface.Item, bounds);
                        else host.Windows.Add(surface.Item);
                    }
                    else
                    {
                        Noesis.Panel.SetZIndex(surface.Window, 10000);
                        fallback!.Children.Add(surface.Window);
                    }
                }
                surface.Target = CapturePanel.Identity(session);
                surface.Show(model.Placing, bounds, IsAway(surface));
            }
        }

        /// <summary>Follows the persistent host item to the visual currently bound at the destination.</summary>
        private static Surface? Current(Surface? surface) =>
            surface?.Item is HostItem item ? item.Current : surface;

        /// <summary>Searches at most six visual levels below the root for a menu window container.</summary>
        private static Grid? FirstGrid(DependencyObject item, int depth)
        {
            if (item is Grid grid) return grid;
            if (depth >= 6) return null;
            int count = VisualTreeHelper.GetChildrenCount(item);
            for (int i = 0; i < count; i++)
            {
                var match = FirstGrid(VisualTreeHelper.GetChild(item, i), depth + 1);
                if (match != null) return match;
            }
            return null;
        }

        /// <summary>Requests recovery and resets only the placement preferences Sounding manages.</summary>
        internal void Reset()
        {
            recover = true;
            if (panel?.Managed != true) panelPlacement.Reset();
            if (overlay?.Managed != true) overlayPlacement.Reset();
            if (indicator?.Managed != true) indicatorPlacement.Reset();
            panel?.InvalidatePlacement();
            overlay?.InvalidatePlacement();
            indicator?.InvalidatePlacement();
        }

        /// <summary>Attempts removal of every view even when another view fails to close.</summary>
        internal void Hide()
        {
            try { Remove(ref panel); }
            finally
            {
                try { Remove(ref overlay); }
                finally
                {
                    try { Remove(ref indicator); }
                    finally { host = null; fallback = null; }
                }
            }
        }

        /// <summary>Retires one surface and asks the owning host to remove its item, including a transferred window.</summary>
        private void Remove(ref Surface? surface)
        {
            if (surface == null) return;
            var entry = Current(surface)!;
            surface = null;
            try { entry.Dispose(); }
            finally
            {
                if (host != null)
                {
                    // A popped item belongs to Pop-Out. Its game command hook removes
                    // the item from that host, including the floating desktop window.
                    if (!host.Windows.Remove(entry.Item) && entry.Item is HostItem &&
                        host.AssociatedObject is UIElement target)
                        WindowHostCommands.CloseWindowCommand.Execute(entry.Item, target);
                }
                else if (fallback != null && !entry.Detached) fallback.Children.Remove(entry.Window);
            }
        }

        /// <summary>Stops scene notifications and releases the owned windows.</summary>
        public void Dispose()
        {
            SceneManager.sceneUnloaded -= SceneUnloaded;
            Hide();
        }
    }

    // Pop-Out remembers a host item by its CLR type name. Sharing the base Window
    // type here would cause one view's monitor preference to move the other two.
    internal abstract class HostItem
    {
        private readonly CapturePanel model;
        private readonly IList<object> home;
        internal Surface Current { get; private set; }

        /// <summary>Retains a stable item and the original host list across presentation changes.</summary>
        protected HostItem(Surface surface, CapturePanel model, IList<object> home)
        {
            Current = surface;
            this.model = model;
            this.home = home;
        }

        // Noesis binds the destination presenter after removing the source.
        // A visual cannot have two parents. Keep the data item, replace only
        // the unloaded visual, and never read a retired native window.
        /// <summary>Provides the visual for the destination's Window binding, or null after retirement.</summary>
        /// <remarks>Reading this property may rebuild a detached surface and transfer pending edits.</remarks>
        public Window? Window
        {
            get
            {
                if (Current.Retired) return null;
                if (Current.Detached) Current = Current.Rebind(model);
                Current.PreparePresentation(home.Contains(this));
                return Current.Window;
            }
        }
    }

    internal sealed class SoundingPanel : HostItem
    {
        /// <summary>Gives the panel a distinct type for Pop-Out placement memory.</summary>
        internal SoundingPanel(Surface view, CapturePanel model, IList<object> home) : base(view, model, home) { }
    }

    internal sealed class SoundingOverlay : HostItem
    {
        /// <summary>Keeps the overlay's remembered destination independent of the panel.</summary>
        internal SoundingOverlay(Surface view, CapturePanel model, IList<object> home) : base(view, model, home) { }
    }

    internal sealed class SoundingIndicator : HostItem
    {
        /// <summary>Keeps the recording indicator's monitor preference separate from the other views.</summary>
        internal SoundingIndicator(Surface view, CapturePanel model, IList<object> home) : base(view, model, home) { }
    }


    internal sealed class Surface : IDisposable
    {
        internal readonly Window Window;
        internal object Item { get; private set; }
        internal Guid Target, ConfirmationId;
        private readonly FrameworkElement root;
        private readonly ViewPlacement placement;
        private float hostWidth, hostHeight, windowHeight, panelHeight;
        private readonly CaptureView kind;
        private readonly TranslateTransform position;
        private Action<ViewCommand, Guid>? queue;
        private readonly Button?[] buttons = new Button?[(int)ViewCommand.Discard + 1];
        private readonly Dictionary<string, object> named = new Dictionary<string, object>();
        private readonly TextBox[]? fields;
        private bool painting;
        private int changed;
        private string[]? edits;
        internal string? PaintedPhase { get; set; }
        private string? paintedNote;
        private static readonly string[] NoteKeys = { "label", "category", "note", "closing", "investigation" };
        private const int FirstNote = 7;
        internal readonly string?[] ReviewTargets = new string?[(int)ViewCommand.Discard + 1];
        private static readonly string[] FieldNames =
            { "SessionName", "CaptureName", "Scenario", "PhaseLabel", "PhaseCategory", "PhaseNote", "ClosingNote",
              "EditLabel", "EditCategory", "EditNote", "EditClosing", "Investigation" };
        private readonly PlacementOwners owners;
        private bool visible, away, presented;
        internal bool Retired => queue == null;
        internal WindowTransfer Transfer;
        private (float X, float Y) homePosition;
        private object? gameContext;
        internal bool Managed { get; private set; }
        private Thumb? dragHeader;
        private (float X, float Y) dragOrigin;

        /// <summary>Builds one game window from embedded templates and connects its controls to queued input.</summary>
        internal Surface(CaptureView kind, ViewPlacement placement, Action<ViewCommand, Guid> queue, PlacementOwners owners)
        {
            this.owners = owners;
            this.placement = placement;
            this.kind = kind;
            this.queue = queue;
            string name = "Sounding" + kind;
            root = Parse<FrameworkElement>(kind.ToString());
            position = new TranslateTransform();
            Window = new Window();
            Item = Window;
            Window.Name = name;
            Window.Width = root.Width;
            Window.Header = "SOUNDING    /    " + kind.ToString().ToUpperInvariant();
            Window.Content = root;
            Window.CanResize = false;
            Window.Closable = false;
            Window.ButtonsTemplate = Parse<DataTemplate>("TitleButtons");
            Window.Template = Parse<ControlTemplate>("Shell");
            Window.HorizontalAlignment = HorizontalAlignment.Left;
            Window.VerticalAlignment = VerticalAlignment.Top;
            Window.RenderTransform = position;
            Window.Loaded += Loaded;
            Window.Unloaded += Unloaded;
            Window.AddHandler(Button.ClickEvent, new RoutedEventHandler(TitleClick));
            Window.PositionChanged += Moved;
            Window.Dragged += DragStarted;
            if (kind == CaptureView.Panel)
            {
                NativeUi.WithSpacing(root, 8, 3);
                fields = new TextBox[FieldNames.Length];
                edits = new string[FieldNames.Length];
                for (int i = 0; i < fields.Length; i++)
                {
                    var slot = Element<ContentControl>(FieldNames[i]);
                    var editor = NativeUi.Entry("");
                    editor.MaxLength = int.Parse((string)slot.Tag, CultureInfo.InvariantCulture);
                    fields[i] = Mount(slot, editor);
                    fields[i].TextChanged += Edited;
                }
                for (int i = 1; i < buttons.Length; i++)
                {
                    var command = (ViewCommand)i;
                    var slot = Element<ContentControl>(command.ToString());
                    var button = NativeUi.Button(slot.Content as string ?? "", () => Click(command));
                    buttons[i] = Mount(slot, button);
                    // Stop the routed event at the control. The factory callback owns dispatch.
                    button.Click += HandleClick;
                    CopyLocal(slot, button, Control.BackgroundProperty);
                }
            }
        }

        /// <summary>Replaces a layout slot with its factory control before the surface is attached.</summary>
        private T Mount<T>(ContentControl slot, T control) where T : Control
        {
            var layout = (Noesis.Panel)slot.Parent;
            CopyLocal(slot, control, Grid.RowProperty);
            CopyLocal(slot, control, Grid.ColumnProperty);
            CopyLocal(slot, control, FrameworkElement.HeightProperty);
            CopyLocal(slot, control, FrameworkElement.MinWidthProperty);
            CopyLocal(slot, control, FrameworkElement.MarginProperty);
            CopyLocal(slot, control, Control.PaddingProperty);
            CopyLocal(slot, control, UIElement.VisibilityProperty);
            CopyLocal(slot, control, UIElement.FocusableProperty);
            int index = layout.Children.IndexOf(slot);
            string name = slot.Name;
            layout.Children.RemoveAt(index);
            control.Name = name;
            layout.Children.Insert(index, control);
            named[name] = control;
            return control;
        }

        /// <summary>Applies an explicit layout override while preserving the factory's defaults.</summary>
        private static void CopyLocal(DependencyObject slot, DependencyObject control, DependencyProperty property)
        {
            object value = slot.ReadLocalValue(property);
            if (value != DependencyProperty.UnsetValue) control.SetValue(property, value);
        }

        /// <summary>Registers a reusable data template for this view type and preserves the game data context.</summary>
        internal void PrepareHostItem(FrameworkElement bounds, CapturePanel model, IList<object> home)
        {
            HostItem item = kind switch
            {
                CaptureView.Panel => new SoundingPanel(this, model, home),
                CaptureView.Overlay => new SoundingOverlay(this, model, home),
                CaptureView.Indicator => new SoundingIndicator(this, model, home),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            var type = item.GetType();
            // The host copies these templates into its second view. No template
            // captures an instance of Sounding, a window, or the current recording.
            if (!bounds.Resources.Contains(type))
            {
                var template = Parse<DataTemplate>("HostItem");
                template.DataType = type;
                bounds.Resources.Add(type, template);
            }
            // The host item is for the outer template. The controls use the
            // owning game view's context on both screens, like a native window.
            Window.DataContext = gameContext = bounds.DataContext;
            Item = item;
        }

        /// <summary>Gives a floating visual a separate name before its first presentation.</summary>
        internal void PreparePresentation(bool home)
        {
            if (presented) return;
            presented = true;
            // Pop-Out packs its visuals into a texture. Its coordinates (for
            // example 480,480) must never become AGI's saved in-game layout.
            // The host item keeps its stable type on both displays.
            if (!home) Window.Name = "FloatingProfiler" + kind;
        }

        /// <summary>Replaces a detached visual while preserving the item, position, pending edits, and painted targets.</summary>
        internal Surface Rebind(CapturePanel model)
        {
            if (queue == null) return this;
            var next = new Surface(kind, placement, queue, owners) { Item = Item, Target = Target };
            if (kind == CaptureView.Panel) next.root.Height = next.panelHeight = panelHeight;
            next.Window.DataContext = next.gameContext = gameContext;
            next.homePosition = homePosition;
            (next.Window.X, next.Window.Y) = homePosition;
            next.Position();
            // Transfer even edits raised after the previous LateUpdate. The
            // detached visual tree may already be unusable at the next one.
            next.edits = edits;
            next.changed = changed;
            next.PaintedPhase = PaintedPhase;
            next.paintedNote = paintedNote;
            ReviewTargets.CopyTo(next.ReviewTargets, 0);
            next.SetFields(model);
            next.Window.IsHitTestVisible = next.Window.Draggable = kind == CaptureView.Panel || model.Placing;
            Abandon();
            return next;
        }

        /// <summary>Loads a named embedded XAML resource and rejects missing or unparseable views.</summary>
        private static T Parse<T>(string name) where T : class
        {
            using var resource = typeof(Surface).Assembly.GetManifestResourceStream("Sounding." + name + ".xaml")
                ?? throw new InvalidDataException("Missing view " + name);
            using var reader = new StreamReader(resource);
            return NativeUi.FromXaml<T>(reader.ReadToEnd());
        }

        /// <summary>Resolves and caches one required named element for this visual tree.</summary>
        internal T Element<T>(string name) where T : class
        {
            if (!named.TryGetValue(name, out var value))
                named[name] = value = root.FindName(name) ?? throw new InvalidDataException("Missing element " + name);
            return (T)value;
        }

        internal bool Editing
        {
            get
            {
                if (Detached || !visible || fields == null) return false;
                foreach (var field in fields) if (field.IsKeyboardFocusWithin) return true;
                return false;
            }
        }

        /// <summary>Buffers user text by field and ignores changes raised by painting or a retired visual.</summary>
        private void Edited(object sender, RoutedEventArgs args)
        {
            if (painting || Detached || queue == null || fields == null) return;
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i] != sender as TextBox) continue;
                edits![i] = fields[i].Text;
                changed |= 1 << i;
                break;
            }
        }

        // Changes are delivered independently of the shared 4 Hz paint clock.
        /// <summary>Routes changed fields to the model with their original capture and annotation targets.</summary>
        internal void ReadEdits(CapturePanel model, CaptureSession session)
        {
            if (changed == 0 || fields == null) return;
            for (int i = 0; i < fields.Length; i++)
            {
                if ((changed & (1 << i)) == 0) continue;
                if (i < FirstNote) model.Edit(session, Target, FieldNames[i], edits![i]);
                else model.EditNote(session, Target, paintedNote, NoteKeys[i - FirstNote], edits![i]);
            }
            changed = 0;
        }

        /// <summary>Synchronizes displayed text under a guard that suppresses synthetic edit events.</summary>
        internal void SetFields(CapturePanel model)
        {
            if (fields == null) return;
            painting = true;
            try
            {
                Set(0, model.SessionText);
                Set(1, model.CaptureText);
                Set(2, model.Scenario);
                Set(3, model.PhaseLabel);
                Set(4, model.PhaseCategory);
                Set(5, model.PhaseNote);
                Set(6, model.ClosingNote);
                if ((changed >> FirstNote) == 0) paintedNote = model.NoteId;
                for (int i = 0; i < NoteKeys.Length; i++) Set(i + FirstNote, model.NoteText(NoteKeys[i]));
            }
            finally { painting = false; }
            void Set(int i, string value)
            {
                if (fields[i].Text != value) fields[i].Text = value;
            }
        }

        /// <summary>Updates a required named text block on this surface.</summary>
        internal void Label(string name, string text) => Element<TextBlock>(name).Text = text;
        /// <summary>Sets availability and shows a reason on disabled controls.</summary>
        internal void Enable(ViewCommand command, bool enabled, string? reason = null)
        {
            var button = buttons[(int)command]!;
            button.IsEnabled = enabled;
            Tooltip(button, enabled ? null : reason, true);
        }

        /// <summary>Uses the Controls tooltip and reuses it when a refresh leaves the message unchanged.</summary>
        internal static void Tooltip(Button button, string? text, bool showOnDisabled = false)
        {
            if (text == null)
            {
                if (button.ToolTip != null) button.ToolTip = null;
                return;
            }
            if (button.ToolTip is ToolTip { Content: TextBlock label } && label.Text == text) return;
            NativeUi.WithTooltip(button, text);
            ToolTipService.SetShowOnDisabled(button, showOnDisabled);
        }
        /// <summary>Updates the button text without replacing its command binding.</summary>
        internal void Caption(ViewCommand command, string text) => buttons[(int)command]!.Content = text;

        // Noesis can unload and reload this exact window during transfer. The event
        // handlers follow the instance, even when its template children are rebuilt.
        internal bool Detached { get; private set; }
        /// <summary>Rechecks placement ownership and clears transfer state when this window attaches.</summary>
        private void Loaded(object sender, RoutedEventArgs args)
        {
            Detached = false;
            Transfer = default;
            Managed = owners.Manages(Window);
            InvalidatePlacement();
        }

        /// <summary>Stops tracking the old drag handle and marks the visual unavailable for painting.</summary>
        private void Unloaded(object sender, RoutedEventArgs args)
        {
            UnhookDrag();
            Detached = true;
        }

        /// <summary>Queues the view-specific close action for the displayed capture.</summary>
        private void TitleClick(object sender, RoutedEventArgs args)
        {
            if (Detached || !visible || queue == null || !(args.Source is Button button) ||
                button.Name != "CloseButton") return;
            args.Handled = true;
            queue(kind switch
            {
                CaptureView.Panel => ViewCommand.ClosePanel,
                CaptureView.Overlay => ViewCommand.CloseOverlay,
                _ => ViewCommand.CloseIndicator
            }, Target);
        }

        /// <summary>Routes a button click using the painted prompt or recording identity.</summary>
        private void Click(ViewCommand command)
        {
            if (Detached || !visible) return;
            queue?.Invoke(command, command == ViewCommand.Confirm || command == ViewCommand.Dismiss ||
                command == ViewCommand.DropChanges ? ConfirmationId : Target);
        }

        /// <summary>Keeps content events separate from the native window's title actions.</summary>
        private static void HandleClick(object sender, RoutedEventArgs args) => args.Handled = true;

        /// <summary>Resolves the initial host position before optional placement providers take control.</summary>
        internal void InitializePosition(FrameworkElement bounds)
        {
            SizePanel(bounds.ActualHeight);
            // Seed a default before optional hosts restore their own layouts.
            (Window.X, Window.Y) = placement.Resolve(bounds.ActualWidth, bounds.ActualHeight, Window.Width, 26);
            homePosition = (Window.X, Window.Y);
            Position();
            Managed = owners.Manages(Window);
        }

        // Pop-Out can keep the texture size it measured at transfer. Reserve the
        // footer even when switching from short controls to a long frozen review.
        /// <summary>Reserves a stable panel height within the supported range for scrolling review.</summary>
        private void SizePanel(float height)
        {
            if (kind == CaptureView.Panel)
                root.Height = panelHeight = Math.Max(490, Math.Min(830, height - 100));
        }

        /// <summary>Updates interaction and constrains home placement without persisting a floating host's coordinates.</summary>
        internal void Show(bool placing, FrameworkElement bounds, bool transferred)
        {
            visible = true;
            away = transferred;
            bool interactive = kind == CaptureView.Panel || placing;
            Window.IsHitTestVisible = interactive;
            Window.Draggable = interactive;
            if (away) return;
            homePosition = (Window.X, Window.Y);
            // The host is available before the new window has a visual parent.
            // Only resolve on layout changes so a refresh cannot undo an ongoing drag.
            float width = bounds.ActualWidth, height = bounds.ActualHeight, content = Window.ActualHeight;
            if (dragHeader == null && width > 0 && height > 0 &&
                (width != hostWidth || height != hostHeight || content != windowHeight))
            {
                hostWidth = width;
                if (height != hostHeight) SizePanel(height);
                hostHeight = height;
                windowHeight = content;
                if (Managed)
                {
                    // Honor the mod's restored position. Only rescue an unreachable title.
                    if (Window.X < 0 || Window.X + Window.Width > width)
                        Window.X = Math.Max(0, Math.Min(Window.X, width - Window.Width));
                    if (Window.Y < 0 || Window.Y + 26 > height)
                        Window.Y = Math.Max(0, Math.Min(Window.Y, height - 26));
                }
                else (Window.X, Window.Y) = placement.Resolve(width, height, Window.Width, content);
                Position();
            }
        }

        /// <summary>Mirrors a game window position change in its render transform.</summary>
        private void Moved(object sender, Noesis.EventArgs args) => Position();
        /// <summary>Translates the visual to the game window's current host coordinates.</summary>
        private void Position()
        {
            position.X = Window.X;
            position.Y = Window.Y;
        }

        // Sea Power raises Dragged at the start of a gesture, before any position deltas.
        /// <summary>Remembers the gesture origin and follows completion on the current header thumb.</summary>
        private void DragStarted(object? sender, Noesis.EventArgs args)
        {
            UnhookDrag();
            dragOrigin = (Window.X, Window.Y);
            dragHeader = Window.HeaderThumb;
            if (dragHeader != null) dragHeader.DragCompleted += DragCompleted;
        }

        /// <summary>Reverts a canceled home drag and saves only a completed move owned by Sounding.</summary>
        private void DragCompleted(object sender, DragCompletedEventArgs args)
        {
            UnhookDrag();
            if (away || Detached || dragOrigin == (Window.X, Window.Y)) return;
            if (args.Canceled)
            {
                (Window.X, Window.Y) = dragOrigin;
                return;
            }
            Managed = owners.Manages(Window);
            if (Managed) return;
            placement.Save(Window.X, Window.Y);
            InvalidatePlacement();
        }

        /// <summary>Releases the completion subscription even if the template has replaced its header.</summary>
        private void UnhookDrag()
        {
            if (dragHeader != null) dragHeader.DragCompleted -= DragCompleted;
            dragHeader = null;
        }

        /// <summary>Forces position resolution on the next eligible home layout.</summary>
        internal void InvalidatePlacement() => hostWidth = 0;

        /// <summary>Disables callbacks without touching a possibly destroyed native tree.</summary>
        internal void Abandon()
        {
            queue = null;
            visible = false;
            Detached = true;
            dragHeader = null;
        }

        /// <summary>Retires input and removes native event handlers only while the visual is attached.</summary>
        public void Dispose()
        {
            visible = false;
            queue = null;
            if (Detached) return;
            Window.RemoveHandler(Button.ClickEvent, new RoutedEventHandler(TitleClick));
            Window.Loaded -= Loaded;
            Window.Unloaded -= Unloaded;
            Window.PositionChanged -= Moved;
            Window.Dragged -= DragStarted;
            if (dragHeader?.IsMouseCaptured == true) dragHeader.ReleaseMouseCapture();
            UnhookDrag();
            if (fields != null)
                foreach (var field in fields) field.TextChanged -= Edited;
            foreach (var button in buttons)
                if (button != null) button.Click -= HandleClick;
        }
    }
}
