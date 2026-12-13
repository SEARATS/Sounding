using System;
using System.IO;
using BepInEx.Configuration;
using Noesis;
using SeapowerUI;
using UnityEngine;
using Window = SeapowerUI.Window;

namespace Sounding
{
    // Only the three owned entries are ever added or removed. A scene can replace the host
    // without replacing the session or the review selection.
    internal sealed class NativeWindows : IDisposable
    {
        private readonly ViewPlacement panelPlacement, overlayPlacement, indicatorPlacement;
        private readonly Action<ViewCommand, Guid> queue;
        private WindowHost? host;
        private Grid? fallback;
        private Surface? panel, overlay, indicator;

        internal NativeWindows(ConfigFile config, Action<ViewCommand, Guid> queue)
        {
            panelPlacement = new ViewPlacement(config, CaptureView.Panel);
            overlayPlacement = new ViewPlacement(config, CaptureView.Overlay);
            indicatorPlacement = new ViewPlacement(config, CaptureView.Indicator);
            this.queue = queue;
        }

        internal string? Scenario => panel?.Scenario;

        internal void Paint(CapturePanel model, CaptureSession session, CaptureView due)
        {
            var next = WindowHostManager.InstanceExists(false) ? WindowHostManager.Instance.CurrentHost : null;
            if (next?.AssociatedObject is FrameworkElement element ? !element.IsLoaded : true) next = null;
            if (next != host || (fallback != null && !fallback.IsLoaded)) Hide();
            host = next;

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
            Sync(ref indicator, CaptureView.Indicator, indicatorPlacement);
            Sync(ref overlay, CaptureView.Overlay, overlayPlacement);
            Sync(ref panel, CaptureView.Panel, panelPlacement);
            indicator?.Label("Recording", session.State == CaptureState.Tail ? "Recording tail" : "Recording");
            if ((due & CaptureView.Overlay) != 0) ViewContent.Overlay(overlay!, model);
            if ((due & CaptureView.Panel) != 0)
            {
                model.Scenario = panel!.Scenario;
                ViewContent.Panel(panel, model, session);
            }

            void Sync(ref Surface? surface, CaptureView view, ViewPlacement placement)
            {
                bool visible = (due & view) != 0;
                if (!visible && surface == null) return;
                if (surface == null)
                {
                    surface = new Surface(view, placement, queue);
                    if (view == CaptureView.Panel) surface.Element<TextBox>("Scenario").Text = model.Scenario;
                    if (host != null) host.Windows.Add(surface.Window);
                    else
                    {
                        Noesis.Panel.SetZIndex(surface.Window, 10000);
                        fallback!.Children.Add(surface.Window);
                    }
                }
                surface.Target = model.Target;
                surface.Show(visible, model.Placing, bounds);
            }
        }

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
            panelPlacement.Reset();
            overlayPlacement.Reset();
            indicatorPlacement.Reset();
            panel?.InvalidatePlacement();
            overlay?.InvalidatePlacement();
            indicator?.InvalidatePlacement();
        }

        internal void Hide()
        {
            Remove(ref panel);
            Remove(ref overlay);
            Remove(ref indicator);
            host = null;
            fallback = null;
        }

        private void Remove(ref Surface? surface)
        {
            if (surface == null) return;
            var entry = surface;
            surface = null;
            entry.Dispose();
            if (host != null) host.Windows.Remove(entry.Window);
            else if (fallback != null) fallback.Children.Remove(entry.Window);
        }

        public void Dispose() => Hide();
    }

    internal sealed class Surface : IDisposable
    {
        internal readonly Window Window;
        internal Guid Target;
        private readonly FrameworkElement root;
        private readonly ViewPlacement placement;
        private float hostWidth, hostHeight, windowHeight;
        private readonly CaptureView kind;
        private readonly TranslateTransform position;
        private Action<ViewCommand, Guid>? queue;
        private readonly Button?[] buttons = new Button?[(int)ViewCommand.Discard + 1];
        private readonly System.Collections.Generic.Dictionary<string, object> named =
            new System.Collections.Generic.Dictionary<string, object>();
        private readonly TextBox? scenario;
        private bool visible;
        private Thumb? dragHeader;
        private (float X, float Y) dragOrigin;

        internal Surface(CaptureView kind, ViewPlacement placement, Action<ViewCommand, Guid> queue)
        {
            this.placement = placement;
            this.kind = kind;
            this.queue = queue;
            string name = "Sounding" + kind;
            root = (FrameworkElement)Parse(kind.ToString());
            position = new TranslateTransform();
            Window = new Window
            {
                Name = name, Width = root.Width, Header = "SOUNDING    /    " + kind.ToString().ToUpperInvariant(),
                Content = root, CanResize = false, Closable = false, Template = (ControlTemplate)Parse("Shell"),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                RenderTransform = position
            };
            Window.PositionChanged += Moved;
            Window.Dragged += DragStarted;
            if (kind == CaptureView.Panel)
            {
                scenario = Element<TextBox>("Scenario");
                for (int i = 1; i < buttons.Length; i++)
                {
                    var button = Element<Button>(((ViewCommand)i).ToString());
                    buttons[i] = button;
                    button.Click += Click;
                }
            }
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

        internal string Scenario => scenario!.Text;
        internal void Label(string name, string text) => Element<TextBlock>(name).Text = text;
        internal void Enable(ViewCommand command, bool enabled) => buttons[(int)command]!.IsEnabled = enabled;
        internal void Caption(ViewCommand command, string text) => buttons[(int)command]!.Content = text;

        private void Click(object sender, RoutedEventArgs args)
        {
            args.Handled = true;
            if (!visible) return;
            for (int i = 1; i < buttons.Length; i++)
                if (buttons[i] == sender as Button) { queue?.Invoke((ViewCommand)i, Target); return; }
        }

        internal void Show(bool show, bool placing, FrameworkElement bounds)
        {
            if (show != visible)
            {
                Window.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                visible = show;
            }
            if (!show) return;
            bool interactive = kind == CaptureView.Panel || placing;
            Window.IsHitTestVisible = interactive;
            Window.Draggable = interactive;
            // The host is available before the new window has a visual parent.
            // Only resolve on layout changes so a refresh cannot undo an ongoing drag.
            float width = bounds.ActualWidth, height = bounds.ActualHeight, content = Window.ActualHeight;
            if (dragHeader == null && width > 0 && height > 0 &&
                (width != hostWidth || height != hostHeight || content != windowHeight))
            {
                hostWidth = width;
                hostHeight = height;
                windowHeight = content;
                (Window.X, Window.Y) = placement.Resolve(width, height, Window.Width, content);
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
            if (args.Canceled || dragOrigin == (Window.X, Window.Y)) return;
            placement.Save(Window.X, Window.Y);
            InvalidatePlacement();
        }

        private void UnhookDrag()
        {
            if (dragHeader != null) dragHeader.DragCompleted -= DragCompleted;
            dragHeader = null;
        }

        internal void InvalidatePlacement() => hostWidth = 0;

        public void Dispose()
        {
            queue = null;
            Window.PositionChanged -= Moved;
            Window.Dragged -= DragStarted;
            UnhookDrag();
            foreach (var button in buttons)
                if (button != null) button.Click -= Click;
        }
    }
}
