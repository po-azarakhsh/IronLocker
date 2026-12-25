using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static IronLock.App.Ui;

namespace IronLock.App;

internal sealed partial class TimerView
{
    private Border? categoryPanel;
    private TextBlock topicToday=null!,topicTotal=null!,categoryError=null!;

    private string CategoryName(long id) =>
        Report!.Categories.FirstOrDefault(x=>x.Id==id)?.Name??TimerCategory.Uncategorized.Name;

    private Border BuildPicker(TimerReport report)
    {
        var choices=report.Categories;
        var selected=Array.FindIndex(choices,c=>c.Id==report.SelectedCategoryId);
        var current=choices[selected];
        var picker=Choice(choices.Select(c=>c.Name),selected);
        picker.Name="TimerCategory";
        AutomationProperties.SetName(picker,"Focus category");
        picker.ToolTip=report.Active?.Kind==TimerKind.Break ?
            "Choose the next Focus category. This break stays with its original category." :
            "Switch topics without taking a break or resetting the Focus reminder.";
        picker.SelectionChanged+=(_,_)=>{
            if(picker.SelectedIndex<0 || pending)return;
            var id=choices[picker.SelectedIndex].Id;
            if(id!=current.Id)_=Load(0,edit:(db,expected,now)=>db.SelectCategory(id,expected,now));
        };
        var add=Btn("+ New",null);
        add.Name="NewCategory";
        var rename=Btn("",null);
        rename.Name="RenameCategory";
        rename.Content=Glyph("\uE70F",15);
        rename.ToolTip="Rename this category in all reports";
        AutomationProperties.SetName(rename,"Rename category");
        rename.Padding=new(10);
        rename.IsEnabled=current.Id!=0;

        static StackPanel Metric(string name,string title,out TextBlock value)
        {
            value=Text("",15,"Ink",true);
            value.Name=name;
            value.FontFamily=new("Cascadia Mono, Consolas");
            return Stack(Text(title,12,"Dim"),value.Space(t:2)).Space(l:20);
        }
        var metrics=Row(Metric("CategoryToday","Focus today",out topicToday),
            Metric("CategoryAllTime","All-time focus",out topicTotal));
        var title=Row(CategoryBreakdown.Dot(current.Id),Text(
            report.Active?.Kind==TimerKind.Break?"Next focus":"Category",14,"Ink",true));
        var selection=Pair(Pair(picker,Row(add.Space(l:9),rename.Space(l:6))),metrics);
        var bar=new DockPanel();
        bar.Children.Add(title.Space(r:14));
        bar.Children.Add(selection);
        categoryError=Text("",13,"Red").Space(t:5);
        categoryError.Visibility=Visibility.Collapsed;
        var content=new Border { Child=bar };
        var container=Stack(content,categoryError);
        add.Click+=(_,_)=>Edit(false);
        rename.Click+=(_,_)=>Edit(true);
        var panel=Surface(container,12,"Card",14);
        panel.Padding=new(18,10,18,10);
        return panel;

        void Edit(bool editing)
        {
            var input=Field(editing?current.Name:"",TimerCategory.MaxNameLength);
            input.Name="CategoryName";
            AutomationProperties.SetName(input,"Category name");
            var save=Btn(editing?"Save":"Create & select",null,true);
            save.Name="SaveCategory";
            void Save()
            {
                var name=input.Text;
                _=Load(0,edit:(db,expected,now)=>editing
                    ? db.RenameCategory(current.Id,name)
                    : db.CreateCategory(name,expected,now));
            }
            save.Click+=(_,_)=>Save();
            input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true; Save();}};
            input.TextChanged+=(_,_)=>categoryError.Visibility=Visibility.Collapsed;
            var cancel=Btn("Cancel",()=>{
                categoryError.Visibility=Visibility.Collapsed;
                content.Child=bar;
            });
            var editor=new DockPanel();
            editor.Children.Add(Text(editing?"Rename category":"New category",14,"Ink",true).Space(r:14));
            editor.Children.Add(Pair(input,Row(cancel.Space(l:10),save.Space(l:8))));
            content.Child=editor;
            input.Focus();
            input.SelectAll();
        }
    }
}
