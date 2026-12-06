using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
namespace IMGViewer;
internal static class ViewerPromotion
{
    internal const string AppUrl="https://frankgp.com/img-viewer";
    internal const string AuthorUrl="https://frankgp.com";
    internal static void Open(string url)=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    internal static bool CopyLink()
    {
        try{Clipboard.SetText(AppUrl);return true;}
        catch(Exception ex) when(ex is ExternalException or InvalidOperationException){return false;}
    }
    internal static void About(Window? owner)
    {
        var dialog=ViewerDialog.Create(owner,"Acerca de IMG Viewer",480);
        var content=new StackPanel();var body=new StackPanel {Margin=new Thickness(24)};
        body.Children.Add(new TextBlock {Text="IMG Viewer",FontSize=24,FontWeight=FontWeights.SemiBold});
        body.Children.Add(new TextBlock {Text="Versión "+Services.Updates.UpdateManifest.CurrentVersionText,Margin=new Thickness(0,6,0,16)});
        body.Children.Add(new TextBlock {Text="Visor, capturas y marcación de imágenes.\nUn proyecto de código abierto.",TextWrapping=TextWrapping.Wrap});
        var author=new TextBlock {Margin=new Thickness(0,16,0,16)};
        author.Inlines.Add("Creado por ");var link=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("Frank GP"));
        var authorLinkStyle=new Style(typeof(System.Windows.Documents.Hyperlink));
        authorLinkStyle.Setters.Add(new Setter(System.Windows.Documents.TextElement.ForegroundProperty,new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(117,191,255))));
        authorLinkStyle.Setters.Add(new Setter(System.Windows.Documents.Inline.TextDecorationsProperty,null));
        var hover=new Trigger {Property=System.Windows.ContentElement.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(System.Windows.Documents.TextElement.ForegroundProperty,new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(166,215,255))));
        hover.Setters.Add(new Setter(System.Windows.Documents.Inline.TextDecorationsProperty,TextDecorations.Underline));
        authorLinkStyle.Triggers.Add(hover);
        var focus=new Trigger {Property=System.Windows.ContentElement.IsKeyboardFocusedProperty,Value=true};
        focus.Setters.Add(new Setter(System.Windows.Documents.TextElement.ForegroundProperty,new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(166,215,255))));
        focus.Setters.Add(new Setter(System.Windows.Documents.Inline.TextDecorationsProperty,TextDecorations.Underline));
        authorLinkStyle.Triggers.Add(focus);link.Style=authorLinkStyle;
        link.Click+=(_,_)=>Open(AuthorUrl);author.Inlines.Add(link);body.Children.Add(author);
        var actions=new WrapPanel();
        var projects=new Button {Content="Ver más proyectos",Margin=new Thickness(0,0,8,8)};projects.Click+=(_,_)=>Open(AuthorUrl);
        var share=new Button {Content="Compartir IMG Viewer",Margin=new Thickness(0,0,0,8)};
        share.Click+=(_,_)=>{share.Content=CopyLink()?"Enlace copiado":"No se pudo copiar. Reintentar";};
        actions.Children.Add(projects);actions.Children.Add(share);body.Children.Add(actions);content.Children.Add(body);content.Children.Add(new Separator());
        var close=new Button {Content="Aceptar",MinWidth=78,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(16,12,16,12),IsDefault=true,IsCancel=true};close.Click+=(_,_)=>dialog.Close();content.Children.Add(close);
        dialog.Content=content;dialog.ShowDialog();
    }
}
