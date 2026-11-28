// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY
// WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
// PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace SL.App.Controls;

/// <summary>
/// PCL 风格的页面动效工具箱：页面进场淡入 + 上浮、列表项错峰入场、元素逐次淡入。
/// 全部走 Composition，独立于 UI 线程布局，掉帧时也不会拖慢滚动。
/// 「界面动效」开关（EnableCardAnimation）关掉后所有方法直接返回，界面变成静态。
/// </summary>
public static class Motion
{
    /// <summary>进场位移距离（像素）。PCL 是 12~16 像素的上浮，这里取 14。</summary>
    public const double EnterOffset = 14;

    /// <summary>进场时长（毫秒）。</summary>
    public const int EnterDuration = 260;

    /// <summary>错峰基准延迟（毫秒），第 N 项延迟 = StaggerBase * N。</summary>
    public const int StaggerBase = 34;

    /// <summary>错峰最大项数，超过后不再累加延迟，避免长列表尾巴等待过久。</summary>
    public const int StaggerLimit = 12;

    // ------------------------------------------------------------ 开关

    /// <summary>动效总开关；设置不可用时按开启处理。</summary>
    public static bool Enabled
    {
        get
        {
            try
            {
                return Infrastructure.AppServices.Settings?.Current?.EnableCardAnimation ?? true;
            }
            catch
            {
                return true;
            }
        }
    }

    // ------------------------------------------------------------ 页面进场

    /// <summary>
    /// 页面进场：透明度 0→1，同时从下方 14px 滑到原位。
    /// 供 NavService 在每次 Frame 导航完成后调用。
    /// </summary>
    public static void PageEnter(FrameworkElement? view)
    {
        if (view is null || !Enabled)
            return;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(view);
            var compositor = visual.Compositor;

            ElementCompositionPreview.SetIsTranslationEnabled(view, true);

            var ease = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

            visual.Opacity = 0f;
            visual.Properties.InsertVector3("Translation", new Vector3(0f, (float)EnterOffset, 0f));

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = TimeSpan.FromMilliseconds(EnterDuration);
            visual.StartAnimation("Opacity", fade);

            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(1f, Vector3.Zero, ease);
            slide.Duration = TimeSpan.FromMilliseconds(EnterDuration);
            visual.StartAnimation("Translation", slide);
        }
        catch
        {
            // 动效失败不影响页面可用性：直接把元素恢复成可见
            try
            {
                view.Opacity = 1;
            }
            catch
            {
                // 忽略
            }
        }
    }

    /// <summary>单个元素淡入（可带延迟），用于对话框内容、状态条等零散元素。</summary>
    public static void FadeIn(UIElement? element, int delayMs = 0, int durationMs = 180)
    {
        if (element is null || !Enabled)
            return;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;

            visual.Opacity = 0f;

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
            fade.Duration = TimeSpan.FromMilliseconds(durationMs);
            fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);

            visual.StartAnimation("Opacity", fade);
        }
        catch
        {
            try
            {
                element.Opacity = 1;
            }
            catch
            {
                // 忽略
            }
        }
    }

    // ------------------------------------------------------------ 列表错峰

    /// <summary>
    /// 面板子元素依次淡入上浮（PCL 的列表入场手感）。
    /// 用 <c>controls:Motion.Stagger="True"</c> 挂到任意 Panel 上即可。
    /// </summary>
    public static void Stagger(Panel? panel)
    {
        if (panel is null || !Enabled)
            return;

        try
        {
            var index = 0;
            foreach (var child in panel.Children)
            {
                if (child is not FrameworkElement element)
                    continue;

                var delay = Math.Min(index, StaggerLimit) * StaggerBase;
                EnterItem(element, delay);
                index++;
            }
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>单个元素的上浮淡入，delayMs 为延迟毫秒。</summary>
    public static void EnterItem(UIElement? element, int delayMs = 0)
    {
        if (element is null || !Enabled)
            return;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;

            ElementCompositionPreview.SetIsTranslationEnabled(element, true);

            var ease = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

            visual.Opacity = 0f;
            visual.Properties.InsertVector3("Translation", new Vector3(0f, 10f, 0f));

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = TimeSpan.FromMilliseconds(220);
            fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            visual.StartAnimation("Opacity", fade);

            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(1f, Vector3.Zero, ease);
            slide.Duration = TimeSpan.FromMilliseconds(220);
            slide.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            visual.StartAnimation("Translation", slide);
        }
        catch
        {
            try
            {
                element.Opacity = 1;
            }
            catch
            {
                // 忽略
            }
        }
    }

    // ------------------------------------------------------------ 附加属性

    /// <summary>页面/容器进场动效：<c>controls:Motion.Enter="True"</c>。</summary>
    public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached(
        "Enter", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnEnterChanged));

    public static void SetEnter(DependencyObject element, bool value)
        => element.SetValue(EnterProperty, value);

    public static bool GetEnter(DependencyObject element)
        => (bool)element.GetValue(EnterProperty);

    private static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
            return;

        element.Loaded -= OnEnterLoaded;
        if (e.NewValue is true)
            element.Loaded += OnEnterLoaded;
    }

    private static void OnEnterLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            element.Loaded -= OnEnterLoaded;
            PageEnter(element);
        }
    }

    /// <summary>列表错峰入场：<c>controls:Motion.Stagger="True"</c>（挂在 Panel 上）。</summary>
    public static readonly DependencyProperty StaggerProperty = DependencyProperty.RegisterAttached(
        "Stagger", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnStaggerChanged));

    public static void SetStagger(DependencyObject element, bool value)
        => element.SetValue(StaggerProperty, value);

    public static bool GetStagger(DependencyObject element)
        => (bool)element.GetValue(StaggerProperty);

    private static void OnStaggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Panel panel)
            return;

        panel.Loaded -= OnStaggerLoaded;
        if (e.NewValue is true)
            panel.Loaded += OnStaggerLoaded;
    }

    private static void OnStaggerLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Panel panel)
            Stagger(panel);
    }

    /// <summary>悬停上浮：<c>controls:Motion.Lift="6"</c>，指针进入时元素上浮指定像素。</summary>
    public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached(
        "Lift", typeof(double), typeof(Motion), new PropertyMetadata(0d, OnLiftChanged));

    public static void SetLift(DependencyObject element, double value)
        => element.SetValue(LiftProperty, value);

    public static double GetLift(DependencyObject element)
        => (double)element.GetValue(LiftProperty);

    private static void OnLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
            return;

        element.PointerEntered -= OnLiftEntered;
        element.PointerExited -= OnLiftExited;

        if (e.NewValue is double value && value > 0)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            element.PointerEntered += OnLiftEntered;
            element.PointerExited += OnLiftExited;
        }
    }

    private static void OnLiftEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        ApplyLift(sender as FrameworkElement, true);
    }

    private static void OnLiftExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        ApplyLift(sender as FrameworkElement, false);
    }

    private static void ApplyLift(FrameworkElement? element, bool up)
    {
        if (element is null || !Enabled)
            return;

        try
        {
            var lift = GetLift(element);
            if (lift <= 0)
                return;

            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;

            var animation = compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(1f, new Vector3(0f, up ? (float)-lift : 0f, 0f),
                compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
            animation.Duration = TimeSpan.FromMilliseconds(up ? 170 : 220);

            visual.StartAnimation("Translation", animation);
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>给任意元素补一个显式合成动画锚点（例如需要 Transition 时）。</summary>
    public static void Prepare(FrameworkElement? element)
    {
        if (element is null)
            return;

        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>清掉 Translation，避免复用的虚拟化容器残留位移。</summary>
    public static void ResetTranslation(UIElement? element)
    {
        if (element is null)
            return;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            visual.Opacity = 1f;
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>按元素宽高做一次轻微的横向抖动，用于「输入有误」提示。</summary>
    public static void Shake(UIElement? element)
    {
        if (element is null || !Enabled)
            return;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;

            ElementCompositionPreview.SetIsTranslationEnabled(element, true);

            var animation = compositor.CreateVector3KeyFrameAnimation();
            var ease = compositor.CreateLinearEasingFunction();
            animation.InsertKeyFrame(0.0f, Vector3.Zero, ease);
            animation.InsertKeyFrame(0.2f, new Vector3(-6f, 0f, 0f), ease);
            animation.InsertKeyFrame(0.4f, new Vector3(6f, 0f, 0f), ease);
            animation.InsertKeyFrame(0.6f, new Vector3(-4f, 0f, 0f), ease);
            animation.InsertKeyFrame(0.8f, new Vector3(4f, 0f, 0f), ease);
            animation.InsertKeyFrame(1.0f, Vector3.Zero, ease);
            animation.Duration = TimeSpan.FromMilliseconds(340);

            visual.StartAnimation("Translation", animation);
        }
        catch
        {
            // 忽略
        }
    }
}
