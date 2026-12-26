using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Starbright;

public partial class MainWindow
{
    string? Needs(Job job,Func<string,bool>? unavailable=null,bool? runtimeMissing=null)
    {
        try
        {
            unavailable ??= file=>!File.Exists(engine.Paths.Resolve(file));
            var missing=studio.MissingInputs(job).Concat(ModelCatalog.Required(job.Recipe).Where(unavailable)
                .Select(Path.GetFileName)).ToList();
            if(runtimeMissing ?? engine.Paths.Problem!=null)missing.Insert(0,"ComfyUI portable");
            return missing.Count==0 ? null : string.Join(", ",missing);
        }
        catch(InvalidDataException) { return "a valid saved reference"; }
    }

    void SessionLog(string query,int limit=20)
    {
        OpenPanel("Session log");
        var search=Field(query,"Try part of a prompt, a seed or a word like Paused.");
        Add(Note("Find earlier work by prompt, model, seed or outcome. Restore brings the settings back for review."),search);
        search.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){ e.Handled=true;Guard(()=>SessionLog(search.Text)); }};
        Row(Act("Search",()=>SessionLog(search.Text),true),Act("Show all",()=>SessionLog("")));
        Footer(Act("Back to queue",QueuePanel));
        var entries=ledger.Read(query).Take(limit+1).ToList();
        if(entries.Count==0)
            Add(Note(query.Trim()==""?"Your first session appears here after you paint. Find older pictures in History.":"No matches. Try a shorter phrase."));
        foreach(var entry in entries.Take(limit))
        {
            var j=entry.Settings;
            Add(Heading($"{entry.Outcome}   ·   {entry.At:MMM d, yyyy  HH:mm}"),
                Note($"{ModelCatalog.Get(j.Recipe.Model).Name}   ·   {entry.Saved}/{j.Count} saved   ·   Seed {j.Recipe.Seed}\n"+Summary(j)));
            var restore=Act("Restore",()=>Restore(j with { RandomSeed=false }));
            var needs=Needs(j);
            if(needs!=null)Add(Note("Missing "+needs));
            restore.IsEnabled=needs==null;
            if(entry.LastFile is string file)
                Row(Act("View last picture",()=>{
                    var p=PrintStore.Find(gallery,file)??throw new IOException("This picture has moved out of the Gallery.");
                    ShowPrint(p); HideDrawer(this,new());
                },true),restore);
            else Row(restore);
        }
        if(entries.Count>limit)Row(Act("Show more",()=>SessionLog(query,limit+20)));
    }

    void Family(Print selected)
    {
        OpenPanel("Related pictures");
        var prints=Records().ToList();
        var links=new Dictionary<string,List<string>>();
        foreach(var p in prints)
            foreach(var other in new[]{p.Settings?.Parent,p.DraftFile})
            {
                if(string.IsNullOrWhiteSpace(other))continue;
                Link(p.File,other);
                Link(other,p.File);
            }
        void Link(string from,string to)
        {
            if(!links.TryGetValue(from,out var list)) links[from]=list=[];
            list.Add(to);
        }
        var family=new HashSet<string>{selected.File};
        var todo=new Queue<string>();
        todo.Enqueue(selected.File);
        while(todo.TryDequeue(out var file))
            if(links.TryGetValue(file,out var next))
                foreach(var child in next) if(family.Add(child))todo.Enqueue(child);
        var related=prints.Where(p=>family.Contains(p.File)).OrderBy(p=>p.Created).ToList();
        Add(Note(related.Count<=1?"Refine this picture or make a variation to start a family.":"From the earliest saved picture to the latest. Choose a picture to see it on the canvas."));
        int offset=0;
        void Page()
        {
            foreach(var p in related.Skip(offset).Take(16))
            {
                string label=p.File==selected.File?"Current picture":p.File==selected.Settings?.Parent?"Original":p.File==selected.DraftFile?"Draft":
                    p.Settings?.Parent==selected.File||p.DraftFile==selected.File?"Made from this picture":ModelCatalog.Get(p.Recipe.Model).Name;
                var b=Act(label,()=>{ShowPrint(p); HideDrawer(this,new());},p.File==selected.File);
                Row(new Image {Source=Imaging.Read(Path.Combine(gallery,p.File),112),Width=94,Height=94,Margin=new(0,4,12,4)},
                    new StackPanel{VerticalAlignment=VerticalAlignment.Center,Children={b,Note($"{p.Created:MMM d, HH:mm}   ·   {p.Recipe.Seed}")}});
            }
            offset+=16;
            if(offset<related.Count)
            {
                var more=Act("More pictures",()=>{Body.Children.RemoveAt(Body.Children.Count-1);Page();});
                Row(more);
            }
        }
        Page();
        Footer(Act("Back to settings",SettingsPanel));
    }
}
