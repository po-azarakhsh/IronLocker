using System.Windows.Controls;
using Microsoft.Win32;
using static IronLock.App.Ui;

namespace IronLock.App;

public partial class MainWindow
{
    private static async Task<BlockProfile> PresetChange(BlockProfile p, Preset preset,bool add)
    {
        if (!add) return p with
        {
            Apps=p.Apps.Where(a=>!preset.Apps.Any(b=>a.Key==b.Key)).ToArray(),
            Sites=p.Sites.Except(preset.Sites).ToArray()
        };
        AppRule[] apps=await Task.Run(()=>InstalledAppScanner.EnrichAll(preset.Apps));
        return p.Add(apps,preset.Sites);
    }

    private FrameworkElement Profiles()
    {
        var s=draft!=null && draft.Id!=Selected.Id?null:Active;
        bool locked=s!=null;
        var p=s?.Profile??draft??Selected;
        HeaderAction.Content=Row(ProfilePicker().Space(r:10),Btn("+ New",()=>{
            draft=new() { Name="New profile" }; section=0; Draw();
        }));
        var input=Field(p.Name,64);
        input.IsReadOnly=locked;
        input.TextChanged+=(_,_)=>draft=(draft??p) with { Name=input.Text };
        var body=Stack();
        var actions=Row();
        if (locked) actions.Children.Add(Tag("Locked · Add only","Amber"));
        else
        {
            if (p.Id==Selected.Id) actions.Children.Add(Link("Delete",()=>{
                if(Confirm("Delete profile?",p.Name+" will be removed from this computer.","Delete"))
                    _=Send(new(Op.RemoveProfile,p.Id),()=>{ draft=null; current=Guid.Empty; });
            }).Space(r:10));
            actions.Children.Add(Btn("Save profile",()=>_=Send(new(Op.SaveProfile,Profile:draft??p),
                ()=>{current=p.Id; draft=null; Toast("Profile saved");}),true));
        }
        body.Children.Add(Pair(input.Space(r:14),actions).Space(b:17));
        var presets=Wrap();
        var order=PresetOrder.Load();
        int visible=morePresets?order.Length:Math.Min(5,order.Length);
        for(int i=0;i<visible;i++)
        {
            var x=order[i];
            var on=x.Selected(p);
            var chip=Btn("",async ()=>{
                var changed=await PresetChange(draft??p,x,!on);
                if(s!=null) await Send(new(Op.Add,s.Id,new() { Sites=x.Sites,Apps=changed.Apps.Where(a=>x.Apps.Any(z=>z.Key==a.Key)).ToArray() }));
                else {draft=changed;Draw();}
            }).Space(r:6,b:8);
            chip.Content=Row(Logo(x.Name).Space(r:8),Text((on?"✓  ":"+  ")+x.Name,13,on?"Accent":"Ink",true));
            chip.Padding=new(8,6,12,6);
            if(on) {chip.Background=Brush("Selected");chip.BorderBrush=Brush("Accent");chip.Foreground=Brush("Accent");}
            chip.IsEnabled=!locked||!on;
            presets.Children.Add(chip);
        }
        body.Children.Add(presets.Space(b:4));
        if (order.Length>5)
            body.Children.Add(Btn(morePresets?"Hide extra presets":$"More presets ({order.Length-5})",()=>{ morePresets=!morePresets; Draw(); }).Space(b:10));
        string[] labels=[$"Desktop apps  ·  {p.Apps.Length}",$"Websites & URLs  ·  {p.Sites.Length}",$"Exceptions  ·  {p.Exceptions.Length}"];
        body.Children.Add(Columns(8,labels.Select((label,i)=>{
            var b=Btn(label,()=>{section=i;Draw();},i==section);
            return b;
        }).ToArray()).Space(b:15));
        var panel=Stack();
        if (section==0)
        {
            panel.Children.Add(Wrap(Btn("+ Running apps",()=>Pick(false)).Space(r:8),Btn("Installed & Store apps",()=>Pick(true)).Space(r:8),
                Btn("Browse .exe",()=>{
                    var d=new OpenFileDialog{Filter="Windows application (*.exe)|*.exe",CheckFileExists=true};
                    if(d.ShowDialog(this)==true) _=AddApp(d.FileName);
                })).Space(b:12));
            if (p.Apps.Length==0) panel.Children.Add(Text("No desktop apps selected.",14,"Dim").Space(t:16));
            foreach(var a in p.Apps)
            {
                var badge=InstalledAppScanner.IconFor(a.Path);
                var icon=badge==null?(FrameworkElement)Glyph("\uECAA",21,"Accent"):new Image{Source=badge,Width=22,Height=22};
                var text=Text(a.Path??"All matching installations",12,"Dim").Space(t:3);
                text.TextTrimming=TextTrimming.CharacterEllipsis; text.TextWrapping=TextWrapping.NoWrap; text.ToolTip=a.Path;
                var detail=Pair(Stack(Text(a.Name,14,"Ink",true),text),Tag(a.Hash!=null?"PE + SHA-256":"Name / PE"));
                var line=new DockPanel();
                line.Children.Add(icon.Space(r:13)); line.Children.Add(detail);
                panel.Children.Add(RuleRow(line,locked,()=>{ draft=(draft??p) with { Apps=p.Apps.Except([a]).ToArray() }; Draw(); }));
            }
        }
        else
        {
            bool exceptions=section==2;
            if(exceptions)
            {
                var study=Toggle("Strict study mode · Allow only these sites",p.Study).Space(b:13);
                study.IsEnabled=!locked;
                study.Click+=(_,_)=>{draft=(draft??p) with { Study=study.IsChecked==true }; Draw();};
                panel.Children.Add(study);
                panel.Children.Add(Text(p.Study?"All other websites will be blocked.":"Allow paths inside a blocked domain, such as reddit.com/r/matlab.",13,"Dim").Space(b:10));
            }
            if(!locked || !exceptions)
            {
                var field=Field("",512);
                var suggest=Link("",()=>{}); suggest.Visibility=Visibility.Collapsed;
                field.ToolTip="Example: youtube.com/shorts";
                async Task Add(string raw)
                {
                    try
                    {
                        var normalized=DomainNormalizer.Normalize(raw);
                        if(s!=null) {await Send(new(Op.Add,s.Id,new(){Sites=[normalized]}));return;}
                        var updated=draft??p;
                        draft=exceptions?updated with { Exceptions=updated.Exceptions.Append(normalized).Distinct().ToArray() }:
                            updated.Add([], [normalized]);
                        Draw();
                    }
                    catch(Exception ex){Toast(ex.Message);}
                }
                field.TextChanged+=(_,_)=>{
                    var other=DomainNormalizer.Suggest(field.Text);
                    suggest.Content="+ "+other;
                    suggest.Visibility=other==null || p.Sites.Contains(other)?Visibility.Collapsed:Visibility.Visible;
                };
                field.KeyDown+=(_,e)=>{ if (e.Key==System.Windows.Input.Key.Enter) _=Add(field.Text); };
                suggest.Click+=(_,_)=>{ if (DomainNormalizer.Suggest(field.Text) is {} other) _=Add(other); };
                panel.Children.Add(Label("Domain or URL path"));
                panel.Children.Add(Pair(field.Space(r:10),Btn(exceptions?"+ Add exception":"+ Add website",()=>_=Add(field.Text),true)).Space(b:9));
                panel.Children.Add(suggest);
            }
            foreach(string url in exceptions?p.Exceptions:p.Sites)
            {
                var tag=Tag(url.Contains('/')?"Path only":"Full domain",url.Contains('/')?"Green":"Accent");
                panel.Children.Add(RuleRow(Pair(Row(Glyph("\uE774",15,"Dim").Space(r:12),Text(url)),tag),locked,()=>{
                    draft=exceptions?(draft??p) with { Exceptions=p.Exceptions.Except([url]).ToArray() }:
                        (draft??p) with { Sites=p.Sites.Except([url]).ToArray() };
                    Draw();
                }));
            }
        }
        body.Children.Add(Surface(panel));
        return body;
    }

    private static FrameworkElement RuleRow(FrameworkElement line,bool locked,Action remove)
    {
        var control=locked?(FrameworkElement)Glyph("\uE72E",15,"Amber"):Link("Remove",remove);
        return Stack(Line(),Pair(line,control.Space(l:16)).Space(t:11,b:11));
    }

    private async Task AddApp(string path)
    {
        try
        {
            var a=await Task.Run(()=>ProcessFingerprintMatcher.Inspect(path));
            ProcessFingerprintMatcher.Validate(a);
            if (Active is {} s && (draft==null || draft.Id==s.Profile.Id)) await Send(new(Op.Add,s.Id,new(){Apps=[a]}));
            else
            {
                var p=draft??Selected;
                draft=p with { Apps=p.Apps.Where(x=>x.Key!=a.Key).Append(a).ToArray() };
                Draw();
            }
        }
        catch (Exception e) {Toast(e.Message);}
    }

    private void Pick(bool installed)
    {
        var search=Field();
        var results=Stack(Text("Reading applications…",14,"Dim"));
        var dialog=Dialog(installed?"Installed apps":"Running apps",Stack(Label("Filter by name"),search.Space(b:12),results));
        dialog.Loaded+=async (_,_)=>{
            try
            {
                string[] files=await Task.Run(() => installed ? InstalledAppScanner.Installed() : InstalledAppScanner.Running());
                void List()
                {
                    results.Children.Clear();
                    foreach(var file in files.Where(x=>Path.GetFileName(x).Contains(search.Text,StringComparison.OrdinalIgnoreCase)))
                    {
                        var btn=Btn("",()=>{dialog.Close();_=AddApp(file);}).Space(b:5);
                        btn.Content=Row(new Image { Source=InstalledAppScanner.IconFor(file),Width=24,Height=24 }.Space(r:10),
                            Text(Path.GetFileName(file),14,"Ink",true));
                        btn.ToolTip=file;
                        btn.HorizontalContentAlignment=HorizontalAlignment.Left;
                        results.Children.Add(btn);
                    }
                    if (results.Children.Count==0) results.Children.Add(Text("No matches. Try Browse .exe.",14,"Dim"));
                }
                search.TextChanged+=(_,_)=>List(); List();
            }
            catch (Exception ex){dialog.Close();Toast(ex.Message);}
        };
        dialog.ShowDialog();
    }
}
