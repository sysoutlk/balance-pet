// 系统托盘：显示/最小化、快捷面板、专注、刷新、全部设置、退出，以及全局快捷键和气泡通知。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace BalancePet
{
    internal sealed class TrayIcon : IDisposable
    {
        private readonly Engine engine;
        private readonly NotifyIcon icon;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem showItem;
        private readonly ToolStripMenuItem focusItem;
        private readonly ToolStripMenuItem focusStartItem;
        private readonly List<ToolStripMenuItem> focusDurationItems = new List<ToolStripMenuItem>();
        private HotKeyWindow hotKey;

        public TrayIcon(Engine engine)
        {
            this.engine = engine;
            Icon appIcon = null;
            try
            {
                appIcon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            }
            catch
            {
            }
            if (appIcon == null) appIcon = SystemIcons.Application;

            icon = new NotifyIcon();
            icon.Icon = appIcon;
            icon.Text = "余额桌宠";
            icon.Visible = true;

            menu = new ContextMenuStrip();
            showItem = new ToolStripMenuItem("最小化桌宠");
            showItem.Click += delegate { engine.ToggleAllMinimized(); };
            menu.Items.Add(showItem);
            ToolStripMenuItem quick = new ToolStripMenuItem("快捷调整");
            quick.Click += delegate { engine.ShowQuickPanel(); };
            menu.Items.Add(quick);
            focusItem = new ToolStripMenuItem("专注");
            focusStartItem = new ToolStripMenuItem("开始专注");
            focusStartItem.Click += delegate { engine.ToggleFocus(); };
            focusItem.DropDownItems.Add(focusStartItem);
            focusItem.DropDownItems.Add(new ToolStripSeparator());
            foreach (int minutes in new int[] { 5, 10, 15, 20, 25, 30, 45, 60, 90 })
            {
                int value = minutes;
                ToolStripMenuItem item = new ToolStripMenuItem(
                    minutes.ToString() + " 分钟");
                item.Click += delegate { engine.SetFocusMinutes(value); };
                focusItem.DropDownItems.Add(item);
                focusDurationItems.Add(item);
            }
            menu.Items.Add(focusItem);
            ToolStripMenuItem refresh = new ToolStripMenuItem("刷新余额");
            refresh.Click += delegate { engine.RefreshData(); };
            menu.Items.Add(refresh);
            ToolStripMenuItem settings = new ToolStripMenuItem("全部设置");
            settings.Click += delegate { engine.ShowFullSettings(); };
            menu.Items.Add(settings);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem quit = new ToolStripMenuItem("退出");
            quit.Click += delegate { engine.Quit(); };
            menu.Items.Add(quit);
            icon.ContextMenuStrip = menu;
            menu.Opening += delegate { UpdateMenu(); };
            icon.DoubleClick += delegate { engine.ShowQuickPanel(); };

            if (engine.HotKeyEnabled)
            {
                hotKey = new HotKeyWindow(delegate
                {
                    if (System.Windows.Application.Current != null)
                        System.Windows.Application.Current.Dispatcher.BeginInvoke(
                            new Action(engine.ToggleQuickPanel));
                    else
                        engine.ToggleQuickPanel();
                });
                if (!hotKey.Register())
                {
                    Log.Write("global hotkey registration failed");
                    hotKey.Dispose();
                    hotKey = null;
                }
            }
            UpdateMenu();
        }

        public void UpdateStatus(string text)
        {
            if (string.IsNullOrEmpty(text)) text = "余额桌宠";
            if (text.Length > 63) text = text.Substring(0, 60) + "...";
            try
            {
                icon.Text = text;
            }
            catch
            {
            }
        }

        public void Notify(string title, string text)
        {
            if (!engine.NotificationsEnabled) return;
            try
            {
                icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);
            }
            catch
            {
            }
        }

        public void RefreshMenu()
        {
            UpdateMenu();
        }

        private void UpdateMenu()
        {
            showItem.Text = engine.AllPetsMinimized ? "显示桌宠" : "最小化桌宠";
            focusItem.Text = (engine.FocusActive ? "专注中 · " : "专注 · ")
                + engine.FocusMinutes.ToString() + " 分钟";
            focusStartItem.Text = engine.FocusActive ? "结束专注" : "开始专注";
            foreach (ToolStripMenuItem item in focusDurationItems)
            {
                int minutes;
                if (int.TryParse(item.Text.Replace(" 分钟", ""), out minutes))
                    item.Checked = minutes == engine.FocusMinutes;
                item.Enabled = !engine.FocusActive;
            }
        }

        public void Dispose()
        {
            try
            {
                icon.Visible = false;
                icon.Dispose();
                menu.Dispose();
                if (hotKey != null) hotKey.Dispose();
            }
            catch
            {
            }
        }

        private sealed class HotKeyWindow : NativeWindow, IDisposable
        {
            private const int HotKeyId = 0x5B11;
            private readonly Action callback;
            private bool registered;

            public HotKeyWindow(Action callback)
            {
                this.callback = callback;
                CreateHandle(new CreateParams());
            }

            public bool Register()
            {
                if (Handle == IntPtr.Zero) return false;
                registered = Native.RegisterHotKey(Handle, HotKeyId,
                    Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.B);
                return registered;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotKeyId)
                {
                    try
                    {
                        callback();
                    }
                    catch
                    {
                    }
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                try
                {
                    if (registered) Native.UnregisterHotKey(Handle, HotKeyId);
                }
                catch
                {
                }
                registered = false;
                if (Handle != IntPtr.Zero) DestroyHandle();
            }
        }
    }
}
