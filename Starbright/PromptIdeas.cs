using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Starbright;

public partial class MainWindow
{
    readonly DispatcherTimer typing=new(){Interval=TimeSpan.FromMilliseconds(190)};
    List<PromptPair>? recentWords;
    bool composing;
    List<PromptPair> RecentWords()=>recentWords??=ledger.Read("").Where(x=>x.Saved>0)
        .Select(x=>new PromptPair(x.Settings.Recipe.Prompt,x.Settings.Recipe.Negative)).Take(200).ToList();

    void HideHints()
    {
        typing.Stop();
        Hints.Visibility=Visibility.Collapsed;
    }
    void SetupHints()
    {
        void Schedule()
        {
            HideHints();
            if(Prompt.IsKeyboardFocused && !composing)typing.Start();
        }
        Prompt.SelectionChanged+=(_,_)=>Schedule();
        Prompt.TextChanged+=(_,_)=>Schedule();
        Prompt.LostKeyboardFocus+=(_,_)=>{composing=false;HideHints();};
        TextCompositionManager.AddPreviewTextInputStartHandler(Prompt,(_,_)=>{composing=true;HideHints();});
        Prompt.PreviewTextInput+=(_,_)=>{composing=false;Schedule();};
        typing.Tick+=(_,_)=>{
            typing.Stop();
            try { ShowHints(); }
            catch(System.IO.IOException){HideHints();}
            catch(UnauthorizedAccessException){HideHints();}
        };
    }

    static string[] Parts(string text)=>text.Split([',','\n','\r'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    internal static List<string> Suggest(string text,string query,List<Tag> tags,IEnumerable<PromptPair> history)
    {
        var cmp=StringComparer.OrdinalIgnoreCase;
        var context=Parts(text).ToHashSet(cmp);
        string key=query.Replace('_',' ');
        var score=new Dictionary<string,int>(cmp);
        foreach(var pair in history)
        {
            var parts=Parts(pair.Positive);
            int weight=parts.Any(context.Contains)?6:1;
            foreach(var part in parts.Distinct(cmp))
                if(part.Length<=48 && part.IndexOfAny(['{','}',':','(',')'])<0)
                    score[part]=score.GetValueOrDefault(part)+weight;
        }
        if(key.Length==0)
        {
            void Related(string topic,params string[] options)
            {
                if(!context.Any(c=>c.Contains(topic,StringComparison.OrdinalIgnoreCase)))return;
                foreach(string option in options)score[option]=score.GetValueOrDefault(option)+4;
            }
            Related("moon","starry sky","silver rim light","night garden");
            Related("forest","sunbeams","mist","mossy stones");
            Related("rose","petals","butterflies","garden arch");
            Related("sea","ocean breeze","seashells","sparkling water");
            Related("portrait","soft light","shallow depth of field","eye contact");
            Related("library","stained glass","floating dust","warm candlelight");
            Related("snow","winter coat","falling snow","blue hour");
        }
        var groups=tags.Where(t=>context.Contains(t.English)).Select(t=>t.Group).ToHashSet();
        IEnumerable<Tag> candidates=tags.Concat(score.Keys.Select(k=>new Tag("Recent","",k)));
        if(key.Length>=2)candidates=candidates.Concat(GeneralTags.Value);
        return candidates.Where(t=>!context.Contains(t.English) && (t.English.Contains(key,StringComparison.OrdinalIgnoreCase)
                || t.Japanese.Contains(key,StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(t=>t.English,cmp)
            .OrderByDescending(t=>t.English.StartsWith(key,StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(t=>score.GetValueOrDefault(t.English)+(t.Favorite?12:0)+(groups.Contains(t.Group)?3:0))
            .Take(3).Select(t=>t.English).ToList();
    }

    internal void ShowHints()
    {
        var text=Prompt.Text;
        var (start,length,query)=PromptRange.Get(text,Prompt.SelectionStart,Prompt.SelectionLength);
        bool related=query.Length==0;
        if(related)
        {
            start=Prompt.CaretIndex;
            if(Prompt.SelectionLength>0 || start!=text.Length || !text.TrimEnd().EndsWith(','))return;
            if(text.Count(c=>c=='{')!=text.Count(c=>c=='}') || text.Count(c=>c=='(')!=text.Count(c=>c==')'))return;
        }
        var matches=Suggest(text,query,studio.Book.Tags,RecentWords());
        Hints.Children.Clear();
        if(matches.Count==0)return;
        Hints.Children.Add(Note(related?"Related ideas   ·   Tab to add the first":"Suggestions   ·   Tab to complete   ·   Esc to hide"));
        foreach(string word in matches)
        {
            var button=Act(word,()=>{
                HideHints();
                if(Prompt.Text!=text)return;
                string insert=(related && text.EndsWith(',')?" ":"")+word;
                if(text.Length-length+insert.Length>Prompt.MaxLength)return;
                Prompt.Select(start,length);
                Prompt.SelectedText=insert;
                Prompt.Select(start+insert.Length,0);
                Prompt.Focus();
                HideHints();
            });
            button.Focusable=false;
            button.HorizontalContentAlignment=HorizontalAlignment.Left;
            button.Padding=new(8,3,8,3);
            button.Margin=new(0,1,0,1);
            button.ToolTip=word;
            button.Content=new TextBlock {Text=word,TextTrimming=TextTrimming.CharacterEllipsis};
            Hints.Children.Add(button);
        }
        Hints.Visibility=Visibility.Visible;
    }

    void OpenPrompts(object sender,RoutedEventArgs e)=>Guard(()=>PromptShelf());
    void PromptShelf()
    {
        OpenPanel("Saved & recent prompts");
        Add(Note("Keep a pair of prompts without changing your picture, model or seed. Recent shows the last 200 desktop runs with saved pictures."));
        var name=Field("","Give this pair a unique name");
        Add(Heading("Name this pair"),name);
        Row(Act("Save both prompts",()=>{
            var key=name.Text.Trim();
            if(key=="" || studio.Book.Prompts.ContainsKey(key))throw new ArgumentException("Choose a new name.");
            studio.Book.Prompts.Add(key,new(Prompt.Text,Negative.Text));
            try{studio.Save();}catch{studio.Book.Prompts.Remove(key);throw;}
            PromptShelf();
        },true));
        var search=Field("","Search names and both prompts");
        Add(Heading("Find a prompt"),search);
        var results=new StackPanel();
        Add(results);
        int limit=12;
        void ListPairs()
        {
            results.Children.Clear();
            var items=studio.Book.Prompts.Reverse().Concat(RecentWords().Distinct().Select(p=>new KeyValuePair<string,PromptPair>("Recent",p)))
                .Where(x=>(x.Key+" "+x.Value.Positive+" "+x.Value.Negative).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))
                .Take(limit+1).ToList();
            foreach(var (key,p) in items.Take(limit))
            {
                results.Children.Add(Heading(key));
                foreach(var line in new[]{"＋  "+p.Positive,"−  "+p.Negative})
                {
                    var label=Note(line);
                    label.MaxHeight=55;label.ToolTip=line;
                    results.Children.Add(label);
                }
                void Use(bool pos,bool neg)
                {
                    if(pos)Prompt.Text=p.Positive;
                    if(neg)Negative.Text=p.Negative;
                    HideDrawer(this,new());
                }
                var row=new WrapPanel();
                row.Children.Add(Act("Use both",()=>Use(true,true),true));
                row.Children.Add(Act("Positive only",()=>Use(true,false)));
                row.Children.Add(Act("Negative only",()=>Use(false,true)));
                if(studio.Book.Prompts.TryGetValue(key,out var stored) && ReferenceEquals(stored,p))
                    row.Children.Add(Act("Delete",()=>{
                        if(MessageBox.Show(this,"Remove "+key+" from saved prompts?","Starbright",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                        studio.Book.Prompts.Remove(key);
                        try{studio.Save();}catch{studio.Book.Prompts[key]=p;throw;}
                        ListPairs();
                    }));
                results.Children.Add(row);
            }
            if(items.Count>limit)results.Children.Add(Act("Show more",()=>{limit+=12;ListPairs();}));
            if(items.Count==0)results.Children.Add(Note("No matching prompts yet."));
        }
        search.TextChanged+=(_,_)=>{limit=12;ListPairs();};
        ListPairs();
    }
}
