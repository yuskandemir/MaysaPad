using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MaysaPad;

internal sealed class TrayTheme : ToolStripProfessionalRenderer
{
    static readonly Color Ground=Color.FromArgb(39,39,41);
    static readonly Color Rollover=Color.FromArgb(65,64,64);
    static readonly Color Accent=Color.FromArgb(255,114,55);
    public TrayTheme(){RoundedEdges=false;}
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)=>e.Graphics.Clear(Ground);
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
        using Pen pen=new(Color.FromArgb(78,77,77));
        e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
        if(e.ToolStrip.Items.Count==4){
            var bottom=e.ToolStrip.Items[3].Bounds;
            int y=bottom.Top-e.ToolStrip.Items[3].Margin.Top/2;
            e.Graphics.DrawLine(pen,13,y,e.ToolStrip.Width-14,y);
        }
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
        if(!e.Item.Selected || !e.Item.Enabled)return;
        using SolidBrush b=new(Rollover);
        e.Graphics.FillRoundedRectangle(b,new RectangleF(2,1,e.Item.Width-4,e.Item.Height-2),new SizeF(4,4));
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
        e.TextColor=e.Item.Enabled ? e.Item.Tag is true ? Accent : Color.WhiteSmoke : Color.FromArgb(144,144,147);
        float scale=(e.Item.Owner?.DeviceDpi??96)/96f;
        var g=e.Graphics;
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(10*scale,(e.Item.Height-16*scale)/2);
        g.ScaleTransform(scale,scale);
        using Pen line=new(e.TextColor,1.45f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        switch(e.Item.Name)
        {
            case "Action0":
                g.DrawRoundedRectangle(line,new RectangleF(1,2,14,12),new SizeF(2,2));
                g.DrawLine(line,1,5.5f,15,5.5f);
                break;
            case "Action1":g.DrawRoundedRectangle(line,new RectangleF(2,2,12,12),new SizeF(2,2));break;
            case "Action2":g.DrawArc(line,new RectangleF(1.5f,1.5f,13,13),-52,284);g.DrawLine(line,8,0.5f,8,7);break;
            case "Action3":g.DrawLine(line,2.5f,2.5f,13.5f,13.5f);g.DrawLine(line,2.5f,13.5f,13.5f,2.5f);break;
        }
        g.Restore(state);
        // ToolStripMenuItem calculates a native text rectangle independently of
        // item padding. Reserve the icon column explicitly in device pixels.
        int left=(int)Math.Round(37*scale);
        Rectangle textBounds=new(left,0,Math.Max(1,e.Item.Width-left-(int)(8*scale)),e.Item.Height);
        TextRenderer.DrawText(g,e.Text,e.TextFont,textBounds,e.TextColor,TextFormatFlags.Left|
            TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
    }
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint handle);
    public static Icon MakeLive(Icon source,bool muted)
    {
        using var bitmap=new Bitmap(32,32);
        using(var g=Graphics.FromImage(bitmap))
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.DrawIcon(source,new Rectangle(0,0,32,32));
            g.FillEllipse(Brushes.Black,16,16,16,16);
            if(muted)g.FillRectangle(Brushes.White,19,22,10,4);
            else g.FillEllipse(Brushes.OrangeRed,18,18,12,12);
        }
        var handle=bitmap.GetHicon();
        try {using var temp=Icon.FromHandle(handle);return (Icon)temp.Clone();}
        finally{DestroyIcon(handle);}
    }
}
