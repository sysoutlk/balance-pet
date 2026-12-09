// 抛掷碰撞：参考 dsh-pet 的共享物理实现（src/shared/physics）。
//
// 与旧实现的区别（旧版用整个透明窗口做边界、无重力、遇边只翻速度，看起来“隔空反弹”）：
// 1) 反弹边界按“可见身体”（alpha 包围盒）判定，透明边距不算身体，身体贴到屏幕边缘才弹；
// 2) 每帧按速度拆子步积分，高速时不会整帧跨过边缘再被拉回来；
// 3) 接触面按法向弹性反弹、切向摩擦；法向速度低于阈值就贴住，避免贴边时每帧抖一下。
using System;
using System.Collections.Generic;

namespace BalancePet
{
    /// <summary>抛掷边界：窗口左上角在屏幕上的允许范围（已把可见身体的内缩量算进去）。</summary>
    internal sealed class ThrowBounds
    {
        public double MinX;
        public double MaxX;
        public double MinY;
        public double MaxY;
    }

    internal enum ThrowEdge
    {
        Left,
        Right,
        Ceiling,
        Floor
    }

    /// <summary>本步撞到的边与撞击前的法向速度（px/s）：反馈强度按它算。</summary>
    internal sealed class ThrowImpact
    {
        public ThrowEdge Edge;
        public double Speed;
    }

    internal sealed class ThrowStepResult
    {
        public double X;
        public double Y;
        public double VX;
        public double VY;
        public bool Bounced;
        public bool AtRest;
        public bool HasHit;
        public ThrowImpact Hit;
        public readonly List<ThrowEdge> Contacts = new List<ThrowEdge>();
    }

    internal static class ThrowPhysics
    {
        // 阈值与 dsh-pet 的 shared/physics/constants 同口径。
        public const double MaxStepDt = 0.05;      // 单步最大 dt：后台卡顿恢复后的巨帧不跳变
        public const double RestNormalSpeed = 40;  // 法向速度低于它就贴住，否则重力压着同一面会每帧反弹
        public const double RestTangentSpeed = 15; // 切向速度低于它认为已静止
        public const double RestNormalEps = 1;     // 确认“已经贴住”的法向容差
        public const double SubstepPx = 8;         // 单步最大位移，超过就拆子步
        public const int SubstepMax = 64;

        // 拖拽弹簧（参考 dsh-pet 的 shared/physics/spring）：ζ = c/(2√k) ≈ 1.06，
        // 过阻尼、不 overshoot；越大跟手越紧。
        public const double DragSpringK = 200;
        public const double DragSpringC = 30;

        /// <summary>一帧弹簧步进：返回新的速度，位置由调用方再按 v*dt 推进。</summary>
        public static double SpringStep(double velocity, double position, double target, double dt)
        {
            return velocity + ((target - position) * DragSpringK - velocity * DragSpringC) * dt;
        }

        /// <summary>
        /// 一帧细分积分：按速度拆子步，归约本帧的碰边、最重撞击与接触面。
        /// 入参 x/y 是窗口左上角（屏幕坐标），bounds 已换算成窗口左上角的可用范围。
        /// </summary>
        public static ThrowStepResult Frame(double x, double y, double vx, double vy, double dt,
            ThrowBounds bounds, double gravity, double restitution, double groundFriction, bool ceilingBounce)
        {
            int steps = Substeps(vx, vy, dt);
            double stepDt = ClampDt(dt) / steps;
            ThrowStepResult result = Step(x, y, vx, vy, stepDt, bounds, gravity, restitution, groundFriction, ceilingBounce);
            for (int i = 1; i < steps && !result.AtRest; i++)
            {
                ThrowStepResult next = Step(result.X, result.Y, result.VX, result.VY, stepDt,
                    bounds, gravity, restitution, groundFriction, ceilingBounce);
                next.Bounced = next.Bounced || result.Bounced;
                if (result.HasHit && (!next.HasHit || result.Hit.Speed > next.Hit.Speed))
                {
                    next.Hit = result.Hit;
                    next.HasHit = true;
                }
                for (int c = 0; c < result.Contacts.Count; c++)
                {
                    if (!next.Contacts.Contains(result.Contacts[c])) next.Contacts.Add(result.Contacts[c]);
                }
                result = next;
            }
            return result;
        }

        /// <summary>
        /// 把屏幕工作区换算成“窗口左上角”的可用范围：贴边判定用可见身体（alpha 包围盒），
        /// 不再用整窗——否则素材自带的透明边距会让宠物在离屏幕边缘还差一截时就反弹。
        /// bodyLeft/Top/Right/Bottom 是可见身体在屏幕上的矩形，area* 是所在屏幕的工作区。
        /// </summary>
        public static ThrowBounds BodyBounds(double x, double y, double width, double height,
            double bodyLeft, double bodyTop, double bodyRight, double bodyBottom,
            double areaLeft, double areaTop, double areaRight, double areaBottom)
        {
            double leftInset = bodyLeft - x;
            double rightInset = x + width - bodyRight;
            double topInset = bodyTop - y;
            double bottomInset = y + height - bodyBottom;

            ThrowBounds bounds = new ThrowBounds();
            bounds.MinX = areaLeft - leftInset;
            bounds.MaxX = areaRight - width + rightInset;
            bounds.MinY = areaTop - topInset;
            bounds.MaxY = areaBottom - height + bottomInset;
            // 身体比屏幕还宽/高时两个边界会交叉：固定到中点，避免来回抖。
            if (bounds.MaxX < bounds.MinX)
            {
                double midX = (bounds.MinX + bounds.MaxX) / 2;
                bounds.MinX = midX;
                bounds.MaxX = midX;
            }
            if (bounds.MaxY < bounds.MinY)
            {
                double midY = (bounds.MinY + bounds.MaxY) / 2;
                bounds.MinY = midY;
                bounds.MaxY = midY;
            }
            return bounds;
        }

        /// <summary>
        /// 把窗口左上角夹进可用范围；某侧还有别的屏幕（allow*）时该侧放行，
        /// 让桌宠能拖过屏缝，而不是卡在第一块屏的边缘。
        /// </summary>
        public static bool ClampToBounds(ref double x, ref double y, ThrowBounds bounds,
            bool allowLeft, bool allowRight, bool allowTop, bool allowBottom)
        {
            bool changed = false;
            if (!allowLeft && x < bounds.MinX)
            {
                x = bounds.MinX;
                changed = true;
            }
            else if (!allowRight && x > bounds.MaxX)
            {
                x = bounds.MaxX;
                changed = true;
            }
            if (!allowTop && y < bounds.MinY)
            {
                y = bounds.MinY;
                changed = true;
            }
            else if (!allowBottom && y > bounds.MaxY)
            {
                y = bounds.MaxY;
                changed = true;
            }
            return changed;
        }

        private static ThrowStepResult Step(double x, double y, double vx, double vy, double dtRaw,
            ThrowBounds bounds, double gravity, double restitution, double groundFriction, bool ceilingBounce)
        {
            double dt = ClampDt(dtRaw);
            vy += gravity * dt;
            x += vx * dt;
            y += vy * dt;

            ThrowStepResult result = new ThrowStepResult();
            if (x < bounds.MinX)
            {
                Record(result, ThrowEdge.Left, Math.Abs(vx));
                x = bounds.MinX;
                ResolveContact(ref vx, ref vy, ThrowEdge.Left, restitution, groundFriction, dt);
                result.Bounced = true;
            }
            else if (x > bounds.MaxX)
            {
                Record(result, ThrowEdge.Right, Math.Abs(vx));
                x = bounds.MaxX;
                ResolveContact(ref vx, ref vy, ThrowEdge.Right, restitution, groundFriction, dt);
                result.Bounced = true;
            }
            if (y < bounds.MinY)
            {
                if (ceilingBounce)
                {
                    Record(result, ThrowEdge.Ceiling, Math.Abs(vy));
                    y = bounds.MinY;
                    ResolveContact(ref vx, ref vy, ThrowEdge.Ceiling, restitution, groundFriction, dt);
                    result.Bounced = true;
                }
                else
                {
                    // 关掉天花板反弹时仍然夹住，不让宠物飞出屏幕。
                    y = bounds.MinY;
                    if (vy < 0) vy = 0;
                }
            }
            else if (y >= bounds.MaxY)
            {
                Record(result, ThrowEdge.Floor, Math.Abs(vy));
                y = bounds.MaxY;
                ResolveContact(ref vx, ref vy, ThrowEdge.Floor, restitution, groundFriction, dt);
                result.Bounced = true;
            }

            result.X = x;
            result.Y = y;
            result.VX = vx;
            result.VY = vy;
            result.AtRest = IsResting(result.Contacts, vx, vy);
            return result;
        }

        /// <summary>接触面分解：法向按恢复系数反弹（低速直接贴住），切向按摩擦衰减、方向不变。</summary>
        private static void ResolveContact(ref double vx, ref double vy, ThrowEdge edge,
            double restitution, double groundFriction, double dt)
        {
            double nx;
            double ny;
            NormalOf(edge, out nx, out ny);
            double tx = -ny;
            double ty = nx;
            double vn = vx * nx + vy * ny;
            double vt = vx * tx + vy * ty;
            double normalSpeed = Math.Abs(vn) < RestNormalSpeed ? 0 : Math.Abs(vn) * restitution;
            double tangentSpeed = vt * Math.Max(0, 1 - groundFriction * dt);
            vx = normalSpeed * nx + tangentSpeed * tx;
            vy = normalSpeed * ny + tangentSpeed * ty;
        }

        private static bool IsResting(List<ThrowEdge> contacts, double vx, double vy)
        {
            if (contacts.Count == 0) return false;
            for (int i = 0; i < contacts.Count; i++)
            {
                double nx;
                double ny;
                NormalOf(contacts[i], out nx, out ny);
                double normal = Math.Abs(vx * nx + vy * ny);
                double tangent = Math.Abs(vx * -ny + vy * nx);
                if (normal >= RestNormalEps || tangent >= RestTangentSpeed) return false;
            }
            return true;
        }

        private static void NormalOf(ThrowEdge edge, out double nx, out double ny)
        {
            switch (edge)
            {
                case ThrowEdge.Left:
                    nx = 1;
                    ny = 0;
                    return;
                case ThrowEdge.Right:
                    nx = -1;
                    ny = 0;
                    return;
                case ThrowEdge.Ceiling:
                    nx = 0;
                    ny = 1;
                    return;
                default:
                    nx = 0;
                    ny = -1;
                    return;
            }
        }

        private static void Record(ThrowStepResult result, ThrowEdge edge, double speed)
        {
            result.Contacts.Add(edge);
            if (!result.HasHit || speed > result.Hit.Speed)
            {
                ThrowImpact hit = new ThrowImpact();
                hit.Edge = edge;
                hit.Speed = speed;
                result.Hit = hit;
                result.HasHit = true;
            }
        }

        private static int Substeps(double vx, double vy, double dt)
        {
            double travel = Math.Sqrt(vx * vx + vy * vy) * ClampDt(dt);
            if (!(travel > SubstepPx)) return 1;
            return (int)Math.Min(SubstepMax, Math.Ceiling(travel / SubstepPx));
        }

        private static double ClampDt(double dt)
        {
            return Math.Min(Math.Max(dt, 0), MaxStepDt);
        }
    }
}
