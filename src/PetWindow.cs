// The pet itself: a transparent, always-on-top, non-activating window that walks,
// can be minimized to a small face badge and performs little actions.
//
// The visual is either a user-supplied character image from roles\ or the built-in
// vector mascot, both animated through the same transform group.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace BalancePet
{
    internal sealed class PetWindow : Window
    {
        public static readonly string[] ActionKeys = new string[]
        {
            "hop", "bounce", "spin", "roll", "wobble", "nod", "shake", "wave",
            "clap", "stretch", "yawn", "shy", "startle", "look", "greet",
            "lie", "sleep", "pace", "peek", "stroll", "dash", "follow",
            "fireworks", "hearts", "sparkles", "confetti"
        };

        private readonly Config cfg;
        private readonly TransformGroup group = new TransformGroup();
        private FrameworkElement visual;
        private Grid host;
        private BitmapSource hitSource;      // 用来计算可见碰撞盒的首帧/静态图
        private Canvas propLayer;           // 装扮层（帽子等挂件，画在角色上面）
        private Image propImage;            // 当前挂件
        private string propLoaded = "";     // 已加载的挂件路径，避免反复解码
        private Canvas emotionLayer;        // 情绪符号层（汗滴、zzz、爱心等）
        private FrameworkElement emotionVisual;
        private string emotion = "";
        private double emotionUntil;
        private double emotionClock;
        private TranslateTransform emotionFloat;
        private MeshPetView meshView;       // 单图网格绑定
        private PackDirector packDirector;  // 数据驱动宠物包
        private PetPack pack;
        private string packOverride = "";
        private DateTime packOverrideUntil = DateTime.MinValue;
        private FxLayer fx;                 // 特效层（烟花/爱心/闪光/撒花）
        private RoleAnim animation;
        private WhaleAnimator whale;
        private string animState = "idle";
        private FrameSet activeSet;
        private double animTime;

        public readonly TranslateTransform Bob = new TranslateTransform();
        public readonly ScaleTransform Flip = new ScaleTransform(1, 1);
        public readonly ScaleTransform Squash = new ScaleTransform(1, 1);
        public readonly RotateTransform Spin = new RotateTransform(0);
        public Rect HitBox = new Rect(0, 0, 1, 1); // 可见包围盒（相对窗口 0..1）
        public DateTime LastBumpAt = DateTime.MinValue;
        public bool Minimized;
        private Ellipse minimizedBadge;
        private const double MinimizedSize = 64;

        public string Role = "";
        public int Slot;                    // 0 = main pet, 1..N = clone slots
        public double Scale = 1.0;
        public double BaseWidth = Mascot.BaseWidth;
        public double BaseHeight = Mascot.BaseHeight;
        public double X;
        public double Y;
        public double TargetX;
        public double TargetY;
        public double FinalX;                // 这次散步的最终目的地（折线一段段绕过去）
        public double FinalY;
        public int WalkLegs;                 // 还剩几段折线
        public double WobbleSeed = Program.Rng.NextDouble() * Math.PI * 2;   // 蛇形摆动的相位种子
        private double walkMinX, walkMaxX, walkMinY, walkMaxY;
        public double SpeedFactor = 1.0;
        public double VelocityX;
        public double VelocityY;
        public double Phase;
        public string Mode = "idle";
        public int Facing = 1;
        public DateTime NextWalkAt = DateTime.UtcNow.AddSeconds(3);
        public DateTime NextActionAt = DateTime.UtcNow.AddSeconds(12);
        public string Action = "";
        public string LastActionKey = "";
        public DateTime ActionStart = DateTime.MinValue;
        public DateTime ActionUntil = DateTime.MinValue;
        public double ActionOriginX;
        public int PageIndex;
        public IntPtr Handle = IntPtr.Zero;

        private int appliedX = int.MinValue;
        private int appliedY = int.MinValue;
        private DragState drag;
        private bool suppressNextClick;

        private sealed class DragState
        {
            public Point Start;
            public double OriginX;
            public double OriginY;
            public double LastX;
            public double LastY;
            public DateTime LastAt = DateTime.UtcNow;
            public double VX;
            public double VY;
            public bool Moved;
            public bool NativeLoop;
        }

        public PetWindow(Config config)
        {
            cfg = config;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            // A 1/255 alpha background keeps the whole sprite rectangle hit-testable, so
            // clicks and drags also work on the transparent margins of the artwork.
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            // 置顶由 ui.petTopmost 控制；真实效果还要靠引擎定时重新声明（见 ReassertTopmost）。
            Topmost = config.GetFlagAt("ui.petTopmost", true);
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            RenderTransformOrigin = new Point(0.5, 0.5);
            Phase = Program.Rng.NextDouble() * Math.PI * 2;

            group.Children.Add(Spin);
            group.Children.Add(Squash);
            group.Children.Add(Flip);
            group.Children.Add(Bob);

            UseMascot();

            SourceInitialized += OnSourceInitialized;
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            MouseDoubleClick += OnDoubleClick;
            MouseRightButtonUp += OnRightClick;
            MouseWheel += OnWheel;
            LocationChanged += OnLocationChanged;
        }

        private void AttachVisual(FrameworkElement element)
        {
            visual = element;
            meshView = element as MeshPetView;
            visual.RenderTransform = group;
            visual.RenderTransformOrigin = new Point(0.5, 0.5);
            visual.HorizontalAlignment = HorizontalAlignment.Center;
            visual.VerticalAlignment = VerticalAlignment.Center;
            // 视觉树：角色 → 装扮层（帽子等）→ 特效层（烟花等，在独立窗口里）
            host = new Grid();
            host.ClipToBounds = false;
            host.Children.Add(visual);
            propLayer = new Canvas();
            propLayer.IsHitTestVisible = false;
            host.Children.Add(propLayer);
            emotionLayer = new Canvas();
            emotionLayer.IsHitTestVisible = false;
            host.Children.Add(emotionLayer);
            emotion = "";
            emotionVisual = null;
            Content = host;
            RefreshProp();
            RefreshHitBox();
            if (Minimized)
            {
                // 换角色/重载视觉树后旧头像仍挂在旧 host 上，重新建一个再挂到新树。
                minimizedBadge = null;
                ApplyMinimizedVisual();
            }
        }

        /// <summary>重新计算可见包围盒：有静态图/首帧就用 alpha 包围盒，否则回退整窗。</summary>
        private void RefreshHitBox()
        {
            BitmapSource source = hitSource;
            if (source == null && packDirector != null) source = packDirector.CurrentFrame;
            if (source == null)
            {
                Image image = visual as Image;
                if (image != null) source = image.Source as BitmapSource;
            }
            HitBox = source == null ? new Rect(0, 0, 1, 1) : AlphaBounds.Of(source);
        }

        /// <summary>装扮层：按角色盒子的相对坐标把帽子之类的挂件摆上去（留空 = 不戴）。</summary>
        public void RefreshProp()
        {
            if (propLayer == null) return;
            propLayer.Children.Clear();
            propImage = null;
            propLoaded = "";
            string name = cfg.GetStringAt("props.hat", "");
            if (string.IsNullOrEmpty(name)) return;
            string path = AppPaths.ResolveProp(name);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                BitmapImage bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                propImage = new Image();
                propImage.Source = bitmap;
                propImage.Stretch = Stretch.Uniform;
                propLoaded = path;
                ApplyPropLayout();
                propLayer.Children.Add(propImage);
            }
            catch
            {
                propImage = null;
            }
        }

        private void ApplyPropLayout()
        {
            if (propImage == null) return;
            BitmapSource source = propImage.Source as BitmapSource;
            if (source == null || source.PixelWidth <= 0) return;
            double size = Math.Max(0.05, Math.Min(1.6, cfg.GetNumberAt("props.hatSize", 0.55)));
            double w = Width * size;
            double h = w * source.PixelHeight / source.PixelWidth;
            propImage.Width = w;
            propImage.Height = h;
            double px = Math.Max(-0.5, Math.Min(1.5, cfg.GetNumberAt("props.hatX", 0.5)));
            double py = Math.Max(-0.5, Math.Min(1.5, cfg.GetNumberAt("props.hatY", 0.04)));
            Canvas.SetLeft(propImage, Width * px - w / 2);
            Canvas.SetTop(propImage, Height * py - h / 2);
        }

        private void UseMascot()
        {
            packDirector = null;
            pack = null;
            Role = "";
            Scale = RoleScale("");
            BaseWidth = Mascot.BaseWidth;
            BaseHeight = Mascot.BaseHeight;
            animation = null;
            whale = new WhaleAnimator();
            hitSource = null;
            AttachVisual(whale.Root);
        }

        /// <summary>Loads roles\&lt;role&gt;, falling back to the built-in mascot when the file
        /// is missing (fresh clones have no character art).</summary>
        public bool ApplyRole(string role)
        {
            PetPack pack = PetPack.TryLoad(cfg, role);
            if (pack != null)
            {
                try
                {
                    PackDirector director = new PackDirector(cfg, role, pack);
                    if (!string.IsNullOrEmpty(director.CurrentClip))
                    {
                        Role = role;
                        Scale = RoleScale(role);
                        BaseWidth = director.BaseWidth;
                        BaseHeight = director.BaseHeight;
                        animation = null;
                        whale = null;
                        activeSet = null;
                        animState = "idle";
                        packDirector = director;
                        this.pack = pack;
                        hitSource = director.CurrentFrame;
                        AttachVisual(director.Visual);
                        ResizePet();
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("pack apply failed: " + role + " " + ex.Message);
                }
            }
            RoleAnim loaded = RoleAnim.Load(cfg, role);
            if (loaded == null)
            {
                UseMascot();
                return false;
            }
            try
            {
                FrameSet idle = loaded.For("idle");
                BitmapSource first = idle == null ? null : idle.Advance(0, 1);
                if (first == null)
                {
                    UseMascot();
                    return false;
                }
                FrameworkElement view;
                bool mesh = RigSettings.GetFlag(cfg, role, "mesh", false)
                    && !loaded.Animated
                    && string.Equals(Path.GetExtension(role), ".png", StringComparison.OrdinalIgnoreCase);
                if (mesh)
                {
                    Log.Write("mesh rig role=" + role);
                    view = new MeshPetView(first, cfg, role);
                }
                else
                {
                    Image image = new Image();
                    image.Stretch = Stretch.Fill;
                    image.Source = first;
                    view = image;
                }
                Role = role;
                Scale = RoleScale(role);
                BaseWidth = first.PixelWidth;
                BaseHeight = first.PixelHeight;
                animation = loaded;
                whale = null;
                activeSet = null;
                animState = "idle";
                packDirector = null;
                pack = null;
                hitSource = first;
                AttachVisual(view);
                ResizePet();
                return true;
            }
            catch
            {
                UseMascot();
                return false;
            }
        }

        /// <summary>特效层：没有特效时什么都不做，有就推进粒子（烟花等）。</summary>
        private void UpdateFx(double dt)
        {
            if (fx == null || !fx.Busy) return;
            fx.Update(dt, Width, Height);
        }

        /// <summary>播一段特效（fireworks / hearts / sparkles / confetti）。</summary>
        public void PlayFx(string kind, double seconds)
        {
            PlayFx(kind, seconds, 0, 0);
        }

        /// <summary>播一段特效，dx/dy 是发射点相对桌宠中心的偏移（贴边喷灰用）。</summary>
        public void PlayFx(string kind, double seconds, double dx, double dy)
        {
            if (!cfg.GetFlagAt("fx.enabled", true)) return;
            if (fx == null) fx = new FxLayer();
            fx.Topmost = Topmost;
            fx.Follow(X, Y, Width, Height);
            fx.Start(kind, seconds, dx, dy);
        }

        /// <summary>把窗口重新声明为置顶。Windows 的置顶窗口按激活顺序排队，
        /// 别的置顶程序一激活就会盖住我们，定时重声明能把桌宠拎回最上层。</summary>
        public void ReassertTopmost()
        {
            if (!Topmost || Handle == IntPtr.Zero) return;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }

        /// <summary>切换置顶状态（设置页「始终置顶」），特效窗跟着一起切换。</summary>
        public void SetTopmost(bool topmost)
        {
            Topmost = topmost;
            if (fx != null) fx.Topmost = topmost;
        }

        public bool FxBusy
        {
            get { return fx != null && fx.Busy; }
        }

        public bool IsPetPack { get { return pack != null; } }
        public bool UsesPackActions { get { return pack != null && pack.HasActions; } }

        /// <summary>
        /// 可见碰撞盒（窗口坐标）。窗口本身是透明的，整窗矩形会让两只宠物在还没
        /// 碰到时就互相推开，所以碰撞一律走这里的 alpha 包围盒；镜像时左右翻转。
        /// </summary>
        public Rect HitRect
        {
            get
            {
                double x = HitBox.X;
                if (Facing < 0) x = 1 - HitBox.X - HitBox.Width;
                return new Rect(
                    X + x * Width,
                    Y + HitBox.Y * Height,
                    HitBox.Width * Width,
                    HitBox.Height * Height);
            }
        }

        public bool HasPackState(string state)
        {
            return pack != null && !string.IsNullOrEmpty(state) && pack.States.ContainsKey(state);
        }

        public List<string> PackActionPool()
        {
            if (pack == null) return new List<string>();
            Dictionary<string, object> section = cfg.GetObject("packPools", Role);
            object stored = Json.Get(section, "pool");
            if (stored == null) return pack.DefaultActionPool();
            List<string> result = new List<string>();
            foreach (object item in Json.AsArray(stored))
            {
                string key = Convert.ToString(item, CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(key) && pack.Action(key) != null && !result.Contains(key)) result.Add(key);
            }
            return result;
        }

        /// <summary>宠物包里的全部动作键（不受自动动作池限制，供动作固定下拉使用）。</summary>
        public List<string> PackActionKeys()
        {
            return pack == null ? new List<string>() : pack.ActionKeys();
        }

        public string PickPackAction(bool walking)
        {
            if (pack == null || !pack.HasActions) return "";
            return pack.PickAction(Program.Rng, walking, PackActionPool(), LastActionKey);
        }

        public string PinnedActionKey()
        {
            if (pack != null)
            {
                return ActionPinSettings.ValidAction(cfg, Role, pack, null);
            }
            return ActionPinSettings.ValidAction(cfg, Role, null, new List<string>(ActionKeys));
        }

        public bool PackActionCanWalk(string action)
        {
            PackAction item = pack == null ? null : pack.Action(action);
            return item != null && item.Walking;
        }

        /// <summary>动作的显示名：宠物包用自己的标签，内置角色用引擎的中文动作名。</summary>
        public string ActionLabel(string key)
        {
            if (pack != null)
            {
                PackAction item = pack.Action(key);
                if (item != null && !string.IsNullOrEmpty(item.Label)) return item.Label;
            }
            return Engine.ActionName(key);
        }

        /// <summary>Selects the animation state (idle / walk / one action key / sleep ...).</summary>
        public void SetAnimState(string state)
        {
            if (state == animState) return;
            animState = state;
            activeSet = null;
            if (packDirector != null
                && (string.IsNullOrEmpty(packOverride) || DateTime.UtcNow >= packOverrideUntil))
            {
                packDirector.SetState(state);
            }
        }

        /// <summary>播放一次宠物包里的短动作（例如 click / wave），结束后回到当前状态。</summary>
        public void PlayPackOneShot(string state, double seconds)
        {
            if (packDirector == null || string.IsNullOrEmpty(state)) return;
            if (pack != null)
            {
                PackAction action = pack.Action(state);
                if (action != null && action.Seconds > 0) seconds = action.Seconds;
            }
            packOverride = state;
            packOverrideUntil = DateTime.UtcNow.AddSeconds(Math.Max(0.3, seconds));
            packDirector.SetState(state);
        }

        /// <summary>Advances the frame animation (or the vector mascot) by one tick.</summary>
        public void Advance(double dt, double speed)
        {
            animTime += dt;
            UpdateFx(dt);
            UpdateEmotion(dt);
            if (packDirector != null)
            {
                bool overrideActive = !string.IsNullOrEmpty(packOverride) && DateTime.UtcNow < packOverrideUntil;
                if (!overrideActive && !string.IsNullOrEmpty(packOverride))
                {
                    packOverride = "";
                    packDirector.SetState(animState);
                }
                packDirector.Update(dt, speed);
                return;
            }
            if (meshView != null)
            {
                meshView.Update(dt, animState, Sleeping, 0, "");
                return;
            }
            if (whale != null)
            {
                whale.Update(animTime, speed);
                return;
            }
            if (animation == null) return;
            FrameSet set = animation.For(animState);
            if (set == null || set.Empty) return;
            if (!ReferenceEquals(set, activeSet))
            {
                activeSet = set;
                set.Reset();
            }
            BitmapSource frame = set.Advance(dt, speed);
            Image image = visual as Image;
            if (image != null && frame != null && !ReferenceEquals(image.Source, frame)) image.Source = frame;
        }

        /// <summary>显示一个不依赖角色素材的情绪符号；seconds 后自动淡出。</summary>
        public void SetEmotion(string kind, double seconds)
        {
            if (string.IsNullOrEmpty(kind))
            {
                ClearEmotion();
                return;
            }
            if (!cfg.GetFlagAt("rig.emotion", false)) return;
            emotion = kind;
            emotionUntil = emotionClock + Math.Max(0.8, seconds);
            if (emotionLayer == null) return;
            emotionLayer.Children.Clear();
            emotionVisual = BuildEmotion(kind);
            if (emotionVisual == null) return;
            emotionFloat = new TranslateTransform();
            emotionVisual.RenderTransform = emotionFloat;
            emotionLayer.Children.Add(emotionVisual);
            emotionLayer.Visibility = Visibility.Visible;
            UpdateEmotion(0);
        }

        private void ClearEmotion()
        {
            emotion = "";
            emotionVisual = null;
            if (emotionLayer != null)
            {
                emotionLayer.Children.Clear();
                emotionLayer.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateEmotion(double dt)
        {
            emotionClock += dt;
            if (string.IsNullOrEmpty(emotion) || emotionVisual == null || emotionLayer == null) return;
            double remain = emotionUntil - emotionClock;
            if (remain <= 0)
            {
                ClearEmotion();
                return;
            }
            emotionLayer.Visibility = Visibility.Visible;
            double alpha = Math.Min(1.0, remain / 0.35);
            emotionVisual.Opacity = alpha;
            if (emotionFloat != null) emotionFloat.Y = Math.Sin(emotionClock * 3.2) * 2.0;

            double size = emotionVisual is TextBlock ? ((TextBlock)emotionVisual).FontSize : 0;
            double left = Width * 0.70 - size * 0.5;
            double top = Height * 0.12 - size * 0.5;
            if (emotion == "shy")
            {
                left = 0;
                top = 0;
            }
            Canvas.SetLeft(emotionVisual, left);
            Canvas.SetTop(emotionVisual, top);
        }

        private FrameworkElement BuildEmotion(string kind)
        {
            if (kind == "shy") return BuildBlush();
            string symbol;
            string colour;
            switch (kind)
            {
                case "happy": symbol = "♥"; colour = "#FF5A8A"; break;
                case "worried": symbol = "💧"; colour = "#4FA3FF"; break;
                case "sleepy": symbol = "Zzz"; colour = "#8FA8E8"; break;
                case "angry": symbol = "💢"; colour = "#FF5A5A"; break;
                case "curious": symbol = "?"; colour = "#FFC857"; break;
                case "startle": symbol = "!"; colour = "#FF5A5A"; break;
                default: return null;
            }
            TextBlock text = new TextBlock();
            text.Text = symbol;
            text.FontSize = Math.Max(16, Width * 0.17);
            text.FontWeight = FontWeights.Bold;
            text.Foreground = BrushOf(colour);
            text.FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI, Microsoft YaHei UI");
            text.IsHitTestVisible = false;
            return text;
        }

        private FrameworkElement BuildBlush()
        {
            Canvas blush = new Canvas();
            blush.Width = Width;
            blush.Height = Height;
            double w = Math.Max(8, Width * 0.11);
            double h = Math.Max(4, Height * 0.035);
            for (int i = 0; i < 2; i++)
            {
                System.Windows.Shapes.Ellipse dot = new System.Windows.Shapes.Ellipse();
                dot.Width = w;
                dot.Height = h;
                dot.Fill = BrushOf("#FF8FA8");
                dot.Opacity = 0.75;
                Canvas.SetLeft(dot, Width * (i == 0 ? 0.24 : 0.53));
                Canvas.SetTop(dot, Height * (i == 0 ? 0.31 : 0.31));
                blush.Children.Add(dot);
            }
            return blush;
        }

        private static Brush BrushOf(string hex)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }

        public void ResizePet()
        {
            if (Minimized)
            {
                Width = MinimizedSize;
                Height = MinimizedSize;
                ApplyMinimizedVisual();
                return;
            }
            Width = Math.Max(40, Math.Round(BaseWidth * Scale));
            Height = Math.Max(40, Math.Round(BaseHeight * Scale));
            ApplyPropLayout();
            Opacity = cfg.GetNumber("", "opacity", 1.0);
            Left = Math.Round(X, 1);
            Top = Math.Round(Y, 1);
            appliedX = (int)Math.Round(X);
            appliedY = (int)Math.Round(Y);
        }

        public static double ClampScale(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) value = 1.0;
            return Math.Max(0.4, Math.Min(2.6, Math.Round(value, 3)));
        }

        /// <summary>最小化：收成一个头像小圆标，停在当前中心位置；点击再展开。</summary>
        public void Minimize()
        {
            if (Minimized) return;
            double cx = X + Width / 2;
            double cy = Y + Height / 2;
            Mode = "idle";
            Action = "";
            LastActionKey = "";
            ActionStart = DateTime.MinValue;
            ActionUntil = DateTime.MinValue;
            packOverride = "";
            packOverrideUntil = DateTime.MinValue;
            SpeedFactor = 1.0;
            VelocityX = 0;
            VelocityY = 0;
            Spin.Angle = 0;
            Squash.ScaleX = 1;
            Squash.ScaleY = 1;
            Bob.X = 0;
            Bob.Y = 0;
            if (fx != null) fx.Stop();
            ClearEmotion();
            Minimized = true;
            Width = MinimizedSize;
            Height = MinimizedSize;
            X = cx - MinimizedSize / 2;
            Y = cy - MinimizedSize / 2;
            ClampMinimized();
            ApplyMinimizedVisual();
            ApplyPosition();
        }

        /// <summary>展开最小化头像，保持头像中心不跳。</summary>
        public void Expand()
        {
            if (!Minimized) return;
            double cx = X + Width / 2;
            double cy = Y + Height / 2;
            Minimized = false;
            if (minimizedBadge != null) minimizedBadge.Visibility = Visibility.Collapsed;
            if (visual != null) visual.Visibility = Visibility.Visible;
            if (propLayer != null) propLayer.Visibility = Visibility.Visible;
            if (emotionLayer != null) emotionLayer.Visibility = Visibility.Visible;
            ResizePet();
            X = cx - Width / 2;
            Y = cy - Height / 2;
            Place(X, Y);
            SetIdle();
        }

        private void ClampMinimized()
        {
            ScreenArea area = ScreenArea.ForPoint(X + Width / 2, Y + Height / 2);
            X = Math.Max(area.Left, Math.Min(area.Right - Width, X));
            Y = Math.Max(area.Top, Math.Min(area.Bottom - Height, Y));
        }

        private void ApplyMinimizedVisual()
        {
            if (host == null) return;
            BitmapSource face = BuildMinimizedBitmap();
            if (visual != null) visual.Visibility = Visibility.Collapsed;
            if (propLayer != null) propLayer.Visibility = Visibility.Collapsed;
            if (emotionLayer != null) emotionLayer.Visibility = Visibility.Collapsed;
            if (minimizedBadge == null)
            {
                minimizedBadge = new Ellipse();
                minimizedBadge.Width = MinimizedSize;
                minimizedBadge.Height = MinimizedSize;
                minimizedBadge.HorizontalAlignment = HorizontalAlignment.Center;
                minimizedBadge.VerticalAlignment = VerticalAlignment.Center;
                minimizedBadge.IsHitTestVisible = false;
                minimizedBadge.Stroke = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255));
                minimizedBadge.StrokeThickness = 1.5;
            }
            if (face != null)
            {
                ImageBrush brush = new ImageBrush(face);
                brush.Stretch = Stretch.UniformToFill;
                minimizedBadge.Fill = brush;
            }
            else
            {
                minimizedBadge.Fill = new SolidColorBrush(Color.FromRgb(0x4B, 0x6B, 0xFB));
            }
            if (!host.Children.Contains(minimizedBadge)) host.Children.Add(minimizedBadge);
            minimizedBadge.Visibility = Visibility.Visible;
            Width = MinimizedSize;
            Height = MinimizedSize;
        }

        /// <summary>取当前帧的上半身方形裁切，作为最小化头像。</summary>
        private BitmapSource BuildMinimizedBitmap()
        {
            BitmapSource source = null;
            if (packDirector != null) source = packDirector.CurrentFrame;
            if (source == null) source = hitSource;
            if (source == null)
            {
                Image image = visual as Image;
                if (image != null) source = image.Source as BitmapSource;
            }
            if (source == null && visual != null)
            {
                try
                {
                    int w = (int)Math.Ceiling(Math.Max(1, visual.ActualWidth));
                    int h = (int)Math.Ceiling(Math.Max(1, visual.ActualHeight));
                    if (w > 1 && h > 1)
                    {
                        RenderTargetBitmap bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(visual);
                        source = bitmap;
                    }
                }
                catch
                {
                }
            }
            if (source == null) return null;
            int sw = source.PixelWidth;
            int sh = source.PixelHeight;
            if (sw <= 0 || sh <= 0) return null;
            Rect box = HitBox;
            int cw = Math.Max(1, (int)Math.Round(box.Width * sw));
            int ch = Math.Max(1, (int)Math.Round(box.Height * sh));
            int side = Math.Min(cw, ch);
            if (side > sw) side = sw;
            if (side > sh) side = sh;
            if (side <= 0) return null;
            int left = (int)Math.Round((box.X + box.Width / 2) * sw) - side / 2;
            int top = (int)Math.Round(box.Y * sh);
            if (left < 0) left = 0;
            if (top < 0) top = 0;
            if (left + side > sw) left = sw - side;
            if (top + side > sh) top = sh - side;
            return new CroppedBitmap(source, new Int32Rect(left, top, side, side));
        }

        private double RoleScale(string role)
        {
            string key = string.IsNullOrEmpty(role) ? "__mascot" : role;
            double fallback = cfg.GetNumber("", "scale", 1.0);
            return ClampScale(cfg.GetNumber("roleScales", key, fallback));
        }

        /// <summary>Changes only this pet's size. remember=true keeps the size for the same role
        /// so later clones of that look start at the size you chose.</summary>
        public void SetScale(double value, bool remember)
        {
            Scale = ClampScale(value);
            if (remember) cfg.Set("roleScales", string.IsNullOrEmpty(Role) ? "__mascot" : Role, Scale);
            ResizePet();
        }

        public void Place(double x, double y)
        {
            X = x;
            Y = y;
            ScreenArea area = ScreenArea.ForPoint(X + Width / 2, Y + Height / 2);
            X = Math.Max(area.Left, Math.Min(X, area.Right - Width));
            Y = Math.Max(area.Top, Math.Min(Y, area.Bottom - Height));
            ApplyPosition();
        }

        public void ApplyPosition()
        {
            int x = (int)Math.Round(X);
            int y = (int)Math.Round(Y);
            if (fx != null && fx.Busy) fx.Follow(X, Y, Width, Height);   // 特效窗口跟着桌宠走
            if (Handle != IntPtr.Zero)
            {
                if (x != appliedX || y != appliedY)
                {
                    Native.SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0,
                        Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                    appliedX = x;
                    appliedY = y;
                }
                return;
            }
            Left = X;
            Top = Y;
            appliedX = x;
            appliedY = y;
        }

        public void SetFacing(int value)
        {
            if (value == Facing) return;
            Facing = value;
            Flip.ScaleX = value;
        }

        public bool Sleeping
        {
            get
            {
                if (!cfg.GetFlag("sleep", "enabled", true)) return false;
                int hour = DateTime.Now.Hour;
                int from = (int)cfg.GetNumber("sleep", "fromHour", 23);
                int to = (int)cfg.GetNumber("sleep", "toHour", 7);
                if (from <= to) return hour >= from && hour < to;
                return hour >= from || hour < to;
            }
        }

        /// <summary>立刻停掉当前动作/特效/姿态，用于最小化和专注模式。</summary>
        public void StopCurrentAction()
        {
            Action = "";
            LastActionKey = "";
            ActionStart = DateTime.MinValue;
            ActionUntil = DateTime.MinValue;
            packOverride = "";
            packOverrideUntil = DateTime.MinValue;
            Spin.Angle = 0;
            Squash.ScaleX = 1;
            Squash.ScaleY = 1;
            Bob.X = 0;
            Bob.Y = 0;
            if (fx != null) fx.Stop();
        }

        public void SetIdle()
        {
            SetIdleCore();
        }

        /// <summary>被扔出去/被撞飞的收尾：就地停下。</summary>
        public void SetIdleAfterThrow()
        {
            SetIdleCore();
        }

        private void SetIdleCore()
        {
            Mode = "idle";
            Bob.Y = 0;
            DateTime now = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(PinnedActionKey()))
            {
                NextWalkAt = DateTime.MaxValue;
                NextActionAt = now;
            }
            else
            {
                int min = (int)cfg.GetNumber("walk", "pauseMinSec", 8);
                int max = (int)cfg.GetNumber("walk", "pauseMaxSec", 26);
                if (max <= min) max = min + 1;
                NextWalkAt = now.AddSeconds(Program.Rng.Next(min, max));
                double actionWait = ActionTiming.PauseSeconds(cfg);
                NextActionAt = now.AddSeconds(actionWait);
            }
        }

        /// <summary>拖放结束：停在用户放下的位置。</summary>
        public void SetIdleAfterDrag()
        {
            SetIdleCore();
        }

        public void StartWalk()
        {
            if (!cfg.GetFlag("walk", "enabled", true)) return;
            ScreenArea area = ScreenArea.ForPoint(X + Width / 2, Y + Height / 2);
            double margin = cfg.GetNumber("walk", "marginPx", 12);
            double minX = area.Left + margin;
            double maxX = Math.Max(minX, area.Right - Width - margin);
            double minY = area.Top + margin;
            double maxY = Math.Max(minY, area.Bottom - Height - margin);
            walkMinX = minX;
            walkMaxX = maxX;
            walkMinY = minY;
            walkMaxY = maxY;
            FinalX = minX + Program.Rng.NextDouble() * (maxX - minX);
            FinalY = minY + Program.Rng.NextDouble() * (maxY - minY);
            if (Math.Abs(FinalX - X) < 40)
            {
                FinalX = FinalX > X ? Math.Min(maxX, X + 160) : Math.Max(minX, X - 160);
            }
            // 折线散步：一段一段绕过去（每段带侧向偏移）+ 行进时蛇形摆动，不再是直线冲终点。
            WalkLegs = 2 + Program.Rng.Next(0, 3);
            NextWaypoint();
            SpeedFactor = 0.9 + Program.Rng.NextDouble() * 0.35;
            Mode = "walk";
        }

        /// <summary>
        /// 撞上别的桌宠后重新选一条路：先照常挑路，如果新目标和对方同向，
        /// 就把目标镜像到反方向，避免刚推开又立刻走回对方身上。
        /// </summary>
        public void StartWalkAwayFrom(PetWindow other)
        {
            StartWalk();
            if (Mode != "walk" || other == null) return;
            double ox = other.X + other.Width / 2 - (X + Width / 2);
            double oy = other.Y + other.Height / 2 - (Y + Height / 2);
            double dx = FinalX - X;
            double dy = FinalY - Y;
            if (dx * ox + dy * oy <= 0) return;
            double tx = X - dx;
            double ty = Y - dy;
            FinalX = Math.Max(walkMinX, Math.Min(walkMaxX, tx));
            FinalY = Math.Max(walkMinY, Math.Min(walkMaxY, ty));
            NextWaypoint();
        }

        /// <summary>下一段路点：落在"当前位置 → 终点"的 30%~75% 处，再叠一点垂直方向的偏移。</summary>
        private void NextWaypoint()
        {
            double dx = FinalX - X;
            double dy = FinalY - Y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < 10)
            {
                TargetX = FinalX;
                TargetY = FinalY;
                return;
            }
            double fraction = 0.3 + Program.Rng.NextDouble() * 0.45;
            double px = X + dx * fraction;
            double py = Y + dy * fraction;
            double side = (Program.Rng.NextDouble() * 2 - 1) * Math.Min(130, distance * 0.55);
            px += -dy / distance * side;
            py += dx / distance * side;
            TargetX = Math.Max(walkMinX, Math.Min(walkMaxX, px));
            TargetY = Math.Max(walkMinY, Math.Min(walkMaxY, py));
        }

        /// <summary>走完一段：还有剩的就接着绕（返回 true），路走完了返回 false = 本次散步结束。</summary>
        public bool NextLeg()
        {
            if (WalkLegs <= 0) return false;
            WalkLegs--;
            NextWaypoint();
            return true;
        }

        private static string PickRandomAction(List<string> pool, string avoid)
        {
            if (pool == null || pool.Count == 0) return "";
            List<string> candidates = new List<string>(pool);
            if (candidates.Count > 1) candidates.Remove(avoid);
            return candidates.Count == 0 ? "" : candidates[Program.Rng.Next(candidates.Count)];
        }

        public void StartAction(string action)
        {
            if (IsPetPack)
            {
                StartPackAction(action);
                return;
            }
            string avoid = LastActionKey;
            LastActionKey = "";
            bool pinned = false;
            if (action == "random")
            {
                string fixedAction = PinnedActionKey();
                if (!string.IsNullOrEmpty(fixedAction))
                {
                    action = fixedAction;
                    pinned = true;
                }
                else
                {
                    List<string> pool = cfg.GetStrings("actions", "pool");
                    action = PickRandomAction(pool, avoid);
                    if (string.IsNullOrEmpty(action)) return;
                }
            }
            DateTime now = DateTime.UtcNow;
            double durationScale = ActionTiming.DurationScale(cfg, pinned);
            ActionOriginX = X;
            LastActionKey = action;
            switch (action)
            {
                case "hop": Action = "hop"; ActionUntil = now.AddMilliseconds(480); break;
                case "bounce": Action = "bounce"; ActionUntil = now.AddMilliseconds(950); break;
                case "spin": Action = "spin"; ActionUntil = now.AddMilliseconds(680); break;
                case "roll": Action = "roll"; ActionUntil = now.AddMilliseconds(1200); break;
                case "wobble": Action = "wobble"; ActionUntil = now.AddMilliseconds(1100); break;
                case "nod": Action = "nod"; ActionUntil = now.AddMilliseconds(1200); break;
                case "shake": Action = "shake"; ActionUntil = now.AddMilliseconds(950); break;
                case "wave": Action = "wave"; ActionUntil = now.AddMilliseconds(1300); break;
                case "clap": Action = "clap"; ActionUntil = now.AddMilliseconds(950); break;
                case "stretch": Action = "stretch"; ActionUntil = now.AddMilliseconds(950); break;
                case "yawn": Action = "yawn"; ActionUntil = now.AddMilliseconds(1700); break;
                case "shy": Action = "shy"; ActionUntil = now.AddMilliseconds(1500); break;
                case "startle": Action = "startle"; ActionUntil = now.AddMilliseconds(600); break;
                case "look": Action = "look"; ActionUntil = now.AddMilliseconds(1900); break;
                case "greet": Action = "greet"; ActionUntil = now.AddMilliseconds(1500); break;
                case "lie": Action = "lie"; ActionUntil = now.AddSeconds(6); break;
                case "sleep": Action = "sleep"; ActionUntil = now.AddSeconds(25); break;
                case "pace": Action = "pace"; ActionUntil = now.AddMilliseconds(2600); break;
                case "peek": Action = "peek"; ActionUntil = now.AddSeconds(4); break;
                case "stroll":
                    StartWalk();
                    SpeedFactor = 0.55;
                    Action = "";
                    ActionUntil = DateTime.MinValue;
                    break;
                case "dash":
                    StartWalk();
                    SpeedFactor = 3.0;
                    Action = "";
                    ActionUntil = DateTime.MinValue;
                    break;
                case "follow": Action = "follow"; ActionUntil = now.AddSeconds(12); break;
                // 特效动作：角色自己保持小幅度姿态，真正的"内容"在特效层（粒子）
                case "fireworks": Action = "hop"; ActionUntil = now.AddMilliseconds(600); PlayFx("fireworks", 3.2 * durationScale); break;
                case "hearts": Action = "shy"; ActionUntil = now.AddMilliseconds(900); PlayFx("hearts", 2.8 * durationScale); break;
                case "sparkles": Action = "nod"; ActionUntil = now.AddMilliseconds(700); PlayFx("sparkles", 2.6 * durationScale); break;
                case "confetti": Action = "bounce"; ActionUntil = now.AddMilliseconds(900); PlayFx("confetti", 3.0 * durationScale); break;
                default: return;
            }
            if (ActionUntil != DateTime.MinValue && Math.Abs(durationScale - 1.0) > 0.001)
            {
                ActionUntil = now.AddTicks((long)((ActionUntil - now).Ticks * durationScale));
            }
            ActionStart = now;
        }

        private void StartPackAction(string action)
        {
            string avoid = LastActionKey;
            LastActionKey = "";
            if (pack == null) return;
            bool pinned = false;
            if (action == "random")
            {
                string fixedAction = PinnedActionKey();
                if (!string.IsNullOrEmpty(fixedAction))
                {
                    action = fixedAction;
                    pinned = true;
                }
                else
                {
                    action = pack.PickAction(Program.Rng, false, PackActionPool(), avoid);
                }
            }
            if (string.IsNullOrEmpty(action)) return;
            PackAction item = pack.Action(action);
            if (item == null) return;
            if (Mode == "walk" && !item.Walking) return;
            DateTime now = DateTime.UtcNow;
            double durationScale = ActionTiming.DurationScale(cfg, pinned);
            ActionOriginX = X;
            LastActionKey = action;
            Action = action;
            ActionStart = now;
            ActionUntil = now.AddSeconds(Math.Max(0.2, item.Seconds * durationScale));
            if (pinned && packDirector != null) packDirector.RestartState(action);
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            Handle = new WindowInteropHelper(this).Handle;
            int extended = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
            extended = extended | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, extended);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            ReleaseResources();
        }

        private void ReleaseResources()
        {
            try
            {
                if (fx != null)
                {
                    fx.Close();
                    fx = null;
                }
            }
            catch
            {
            }
            packDirector = null;
            pack = null;
            animation = null;
            whale = null;
            activeSet = null;
            visual = null;
            hitSource = null;
            HitBox = new Rect(0, 0, 1, 1);
            if (host != null) host.Children.Clear();
            host = null;
            if (propLayer != null) propLayer.Children.Clear();
            propLayer = null;
            propImage = null;
            if (emotionLayer != null) emotionLayer.Children.Clear();
            emotionLayer = null;
            emotionVisual = null;
            Content = null;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            drag = new DragState();
            drag.Start = e.GetPosition(this);
            drag.OriginX = X;
            drag.OriginY = Y;
            drag.LastX = X;
            drag.LastY = Y;
            CaptureMouse();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (drag == null) return;
            Point point = e.GetPosition(this);
            double dx = point.X - drag.Start.X;
            double dy = point.Y - drag.Start.Y;
            // 9px 起步才算拖动：双击时手的轻微抖动不会把点击吞掉。
            if (Math.Abs(dx) > 9 || Math.Abs(dy) > 9) drag.Moved = true;
            if (!drag.Moved || drag.NativeLoop) return;

            // Hand the move over to the OS once the mouse is clearly dragging. The native
            // move loop is smooth (no fighting with WPF's own window positioning) and keeps
            // the pet glued to the cursor; positions are sampled through LocationChanged.
            drag.NativeLoop = true;
            drag.LastX = X;
            drag.LastY = Y;
            drag.LastAt = DateTime.UtcNow;
            Mode = "drag";
            Native.ReleaseCapture();
            Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
            FinishDrag(drag);
        }

        private void OnLocationChanged(object sender, EventArgs e)
        {
            if (drag == null || !drag.NativeLoop) return;
            X = Left;
            Y = Top;
            DateTime now = DateTime.UtcNow;
            double span = (now - drag.LastAt).TotalSeconds;
            if (span > 0.02)
            {
                drag.VX = (X - drag.LastX) / span * 0.6 + drag.VX * 0.4;
                drag.VY = (Y - drag.LastY) / span * 0.6 + drag.VY * 0.4;
                drag.LastX = X;
                drag.LastY = Y;
                drag.LastAt = now;
            }
            EventHandler handler = Moved;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (drag == null) return;
            ReleaseMouseCapture();
            FinishDrag(drag);
        }

        private void FinishDrag(DragState state)
        {
            drag = null;
            double moved = Math.Abs(X - state.OriginX) + Math.Abs(Y - state.OriginY);
            if (Minimized)
            {
                Mode = "idle";
                if (moved <= 9)
                {
                    if (suppressNextClick)
                    {
                        suppressNextClick = false;
                        return;
                    }
                    EventHandler clickHandler = Clicked;
                    if (clickHandler != null) clickHandler(this, EventArgs.Empty);
                }
                else
                {
                    ClampMinimized();
                    ApplyPosition();
                }
                return;
            }
            if (moved <= 9)
            {
                Mode = "idle";
                if (suppressNextClick)
                {
                    // The second press of a double click must not fire another single-click action.
                    suppressNextClick = false;
                    return;
                }
                EventHandler handler = Clicked;
                if (handler != null) handler(this, EventArgs.Empty);
                return;
            }
            double speed = Math.Sqrt(state.VX * state.VX + state.VY * state.VY);
            // 抛出要"又快又远"才算：慢速松手只是放下，避免拖出来时误触发抛出。
            double throwSpeed = cfg.GetNumber("throw", "minSpeedPxPerSec", 900);
            if (throwSpeed <= 0) throwSpeed = double.MaxValue;   // 配 0 = 关闭抛出
            double travel = Math.Abs(X - state.OriginX) + Math.Abs(Y - state.OriginY);
            if (travel > 90 && speed > throwSpeed)
            {
                VelocityX = Math.Max(-2400, Math.Min(2400, state.VX));
                VelocityY = Math.Max(-2400, Math.Min(2400, state.VY));
                Mode = "thrown";
                return;
            }
            SetIdleAfterDrag();
        }

        private void OnDoubleClick(object sender, MouseButtonEventArgs e)
        {
            suppressNextClick = true;
            e.Handled = true;
        }

        private void OnRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            EventHandler handler = ContextRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            Action<object, bool> handler = WheelZoomed;
            if (handler != null) handler(this, e.Delta > 0);
        }

        public event EventHandler Clicked;
        public event EventHandler ContextRequested;
        public event EventHandler Moved;
        public event Action<object, bool> WheelZoomed;
    }
}
