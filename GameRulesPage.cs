namespace LagTrace;

public partial class MainWindow {
    bool showRules;
    void RuleControls(Panel parent) {
        var box=new StackPanel();
        parent.Children.Add(new Border{Child=box,Background=chartWell,CornerRadius=new(8),Margin=new(0,13,0,0),Padding=new(14,12,14,12)});
        if(!LocalAccess&&GameCapture.Bundled) {
            var ask=new CheckBox{IsChecked=askAtSignIn,Content=Text("Ask for Windows FPS access when LagTrace starts in the tray",13,Ink),
                VerticalContentAlignment=VerticalAlignment.Center,Margin=new(0,0,0,12)};
            ask.Click+=(_,_)=>{askAtSignIn=ask.IsChecked==true;SavePing();};box.Children.Add(ask);
        }
        var row=Across();
        row.Children.Add(ActionButton("Add game EXE",()=>PickRule(true),true));
        var ignore=ActionButton("Ignore EXE",()=>PickRule(false));ignore.Margin=new(8,0,0,0);row.Children.Add(ignore);
        box.Children.Add(row);
        var info=Text("Select the actual game, not its launcher. Rules use the exact file location and stay on this PC.",13,Slate);
        info.Margin=new(0,9,0,0);box.Children.Add(info);
        foreach(var (path,enabled) in rules.Entries.OrderBy(x=>Path.GetFileName(x.Key),StringComparer.OrdinalIgnoreCase)) {
            var line=new DockPanel{Margin=new(0,8,0,0)};
            var remove=Segment("Remove",()=>ChangeRule(path,null));
            remove.ToolTip="Reset to automatic detection";RightSide(line,remove);
            var label=Bubble(enabled?"Added":"Ignored",enabled?Accent:gatewayGold);
            label.Margin=new(0,0,10,0);line.Children.Add(label);
            var name=Text(path,13,Ink);name.ToolTip=path;
            name.TextTrimming=TextTrimming.CharacterEllipsis;name.TextWrapping=TextWrapping.NoWrap;line.Children.Add(name);
            box.Children.Add(line);
        }
    }
    void PickRule(bool include) {
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Windows application (*.exe)|*.exe",CheckFileExists=true,
            Title=include?"Select the game executable":"Ignore this application"};
        if(picker.ShowDialog(this)==true)ChangeRule(picker.FileName,include);
    }
    internal void ChangeRule(string path,bool? include) {
        var prior=rules.Choice(path);accessHint="";
        if(!rules.Set(path,include))accessHint="Choose a valid EXE. Up to 128 rules are supported.";
        else if(include==true&&GameDetector.Identify(path,rules)==null) {
            rules.Set(path,prior);
            accessHint="Choose the actual game executable. Windows components and common non-game apps are excluded.";
        }else {
            try {rules.Save(RulesFile);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){
                rules.Set(path,prior);accessHint="Could not save game rules. Check local file access.";
            }
        }
        if(currentPage==Game&&viewingMatch==null)ShowGame();
    }
}
