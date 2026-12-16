using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Noesis;
using SeapowerUI;
using UnityEngine;
using UnityEngine.SceneManagement;
using Window = SeapowerUI.Window;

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
        private void SceneUnloaded(Scene unloaded)
        {
            if (unloaded == scene) Abandon();
        }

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
        internal string? ReviewTarget(ViewCommand action) => Current(panel)?.ReviewTargets[(int)action];
        internal void ReadEdits(CapturePanel model, CaptureSession session) =>
            Current(panel)?.ReadEdits(model, session);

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

        private static Surface? Current(Surface? surface) =>
            surface?.Item is HostItem item ? item.Current : surface;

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

        protected HostItem(Surface surface, CapturePanel model, IList<object> home)
        {
            Current = surface;
            this.model = model;
            this.home = home;
        }

        // Noesis binds the destination presenter after removing the source.
        // A visual cannot have two parents. Keep the data item, replace only
        // the unloaded visual, and never read a retired native window.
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
        internal SoundingPanel(Surface view, CapturePanel model, IList<object> home) : base(view, model, home) { }
    }

    internal sealed class SoundingOverlay : HostItem
    {
        internal SoundingOverlay(Surface view, CapturePanel model, IList<object> home) : base(view, model, home) { }
    }

    internal sealed class SoundingIndicator : HostItem
    {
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

        internal Surface(CaptureView kind, ViewPlacement placement, Action<ViewCommand, Guid> queue, PlacementOwners owners)
        {
            this.owners = owners;
            this.placement = placement;
            this.kind = kind;
            this.queue = queue;
            string name = "Sounding" + kind;
            root = (FrameworkElement)Parse(kind.ToString());
            position = new TranslateTransform();
            Window = new Window();
            Item = Window;
            Window.Name = name;
            Window.Width = root.Width;
            Window.Header = "SOUNDING    /    " + kind.ToString().ToUpperInvariant();
            Window.Content = root;
            Window.CanResize = false;
            Window.Closable = false;
            Window.ButtonsTemplate = (DataTemplate)Parse("TitleButtons");
            Window.Template = (ControlTemplate)Parse("Shell");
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
                fields = new TextBox[FieldNames.Length];
                edits = new string[FieldNames.Length];
                for (int i = 0; i < fields.Length; i++)
                {
                    fields[i] = Element<TextBox>(FieldNames[i]);
                    fields[i].TextChanged += Edited;
                }
                for (int i = 1; i < buttons.Length; i++)
                {
                    var button = Element<Button>(((ViewCommand)i).ToString());
                    buttons[i] = button;
                    button.Click += Click;
                }
            }
        }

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
                var template = (DataTemplate)Parse("HostItem");
                template.DataType = type;
                bounds.Resources.Add(type, template);
            }
            // The host item is for the outer template. The controls use the
            // owning game view's context on both screens, like a native window.
            Window.DataContext = gameContext = bounds.DataContext;
            Item = item;
        }

        internal void PreparePresentation(bool home)
        {
            if (presented) return;
            presented = true;
            // Pop-Out packs its visuals into a texture. Its coordinates (for
            // example 480,480) must never become AGI's saved in-game layout.
            // The host item keeps its stable type on both displays.
            if (!home) Window.Name = "FloatingProfiler" + kind;
        }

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

        private static object Parse(string name)
        {
            using var resource = typeof(Surface).Assembly.GetManifestResourceStream("Sounding." + name + ".xaml")
                ?? throw new InvalidDataException("Missing view " + name);
            using var reader = new StreamReader(resource);
            return Noesis.GUI.ParseXaml(reader.ReadToEnd()) ?? throw new InvalidDataException("Cannot load " + name);
        }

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

        internal void Label(string name, string text) => Element<TextBlock>(name).Text = text;
        internal void Enable(ViewCommand command, bool enabled, string? reason = null)
        {
            var button = buttons[(int)command]!;
            button.IsEnabled = enabled;
            ToolTipService.SetShowOnDisabled(button, true);
            ToolTipService.SetToolTip(button, enabled ? null : reason);
        }
        internal void Caption(ViewCommand command, string text) => buttons[(int)command]!.Content = text;

        // Noesis can unload and reload this exact window during transfer. The event
        // handlers follow the instance, even when its template children are rebuilt.
        internal bool Detached { get; private set; }
        private void Loaded(object sender, RoutedEventArgs args)
        {
            Detached = false;
            Transfer = default;
            Managed = owners.Manages(Window);
            InvalidatePlacement();
        }

        private void Unloaded(object sender, RoutedEventArgs args)
        {
            UnhookDrag();
            Detached = true;
        }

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

        private void Click(object sender, RoutedEventArgs args)
        {
            args.Handled = true;
            if (Detached || !visible) return;
            for (int i = 1; i < buttons.Length; i++)
            {
                if (buttons[i] != sender as Button) continue;
                var command = (ViewCommand)i;
                queue?.Invoke(command, command == ViewCommand.Confirm || command == ViewCommand.Dismiss ||
                    command == ViewCommand.DropChanges ? ConfirmationId : Target);
                return;
            }
        }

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
        private void SizePanel(float height)
        {
            if (kind == CaptureView.Panel)
                root.Height = panelHeight = Math.Max(490, Math.Min(830, height - 100));
        }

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

        private void Moved(object sender, Noesis.EventArgs args) => Position();
        private void Position()
        {
            position.X = Window.X;
            position.Y = Window.Y;
        }

        // Sea Power raises Dragged at the start of a gesture, before any position deltas.
        private void DragStarted(object? sender, Noesis.EventArgs args)
        {
            UnhookDrag();
            dragOrigin = (Window.X, Window.Y);
            dragHeader = Window.HeaderThumb;
            if (dragHeader != null) dragHeader.DragCompleted += DragCompleted;
        }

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

        private void UnhookDrag()
        {
            if (dragHeader != null) dragHeader.DragCompleted -= DragCompleted;
            dragHeader = null;
        }

        internal void InvalidatePlacement() => hostWidth = 0;

        internal void Abandon()
        {
            queue = null;
            visible = false;
            Detached = true;
            dragHeader = null;
        }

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
                if (button != null) button.Click -= Click;
        }
    }
}
