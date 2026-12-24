using System.Windows;
using System.Windows.Media.Animation;
namespace MaysaPad;

// Animate only the overlay's own opacity. Layout and audio dispatch are independent.
public static class Hover
{
    public static readonly DependencyProperty AmountProperty=DependencyProperty.RegisterAttached(
        "Amount",typeof(double),typeof(Hover),new PropertyMetadata(0d,Changed));
    public static double GetAmount(DependencyObject element)=>(double)element.GetValue(AmountProperty);
    public static void SetAmount(DependencyObject element,double amount)=>element.SetValue(AmountProperty,amount);
    static void Changed(DependencyObject element,DependencyPropertyChangedEventArgs args)
    {
        if(element is not FrameworkElement overlay)return;
        double before=overlay.Opacity, after=(double)args.NewValue;
        overlay.BeginAnimation(UIElement.OpacityProperty,null);
        // This overlay owns its opacity. SetCurrentValue loses its value when a
        // template trigger is re-evaluated while a selection animation finishes.
        overlay.Opacity=after;
        if(!overlay.IsLoaded || !SystemParameters.ClientAreaAnimation || before==after)return;
        overlay.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(before,after,
            TimeSpan.FromMilliseconds(after>before?108:158)){
            EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}, FillBehavior=FillBehavior.Stop
        });
    }
}
