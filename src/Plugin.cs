using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Renga;

[assembly:System.Reflection.AssemblyVersion("1.6.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("1.6.0.0")]

namespace RengaCutter
{
    public sealed class Plugin:IPlugin
    {
        internal const string Title="Резак · 1.6";
        private IApplication app;
        private ActionEventSource events;
        private bool busy;
        public bool Initialize(string pluginFolder)
        {
            app=new Renga.Application();
            var ui=app.UI;
            var icon=ui.CreateImage();
            icon.LoadFromFile(Path.Combine(pluginFolder,"Cut.png"));
            var action=ui.CreateAction();
            action.DisplayName=Title;
            action.ToolTip="Разделить стену или балку поперёк, перекрытие — по ломаной.";
            action.Icon=icon;
            events=new ActionEventSource(action);
            events.Triggered+=Run;
            var tools=ui.CreateUIPanelExtension();
            tools.AddToolButton(action);
            ui.AddExtensionToPrimaryPanel(tools);
            return true;
        }
        public void Stop()
        {
            if(events!=null)events.Triggered-=Run;
            events=null;app=null;
        }

        internal static string Highlight(IApplication app,int[] ids)
        {
            var set=new HashSet<int>(ids);
            int shown=0;
            try
            {
                if(app.ActiveView==null || app.ActiveView.Type!=ViewType.ViewType_View3D)
                    app.OpenViewByEntity(app.Project.BuildingInfo.Id);
                var view=app.ActiveView;
                if(view==null || view.Type!=ViewType.ViewType_View3D)
                    throw new InvalidOperationException("Не удалось открыть 3D-вид.");
                var mv=view as IModelView;
                if(mv!=null)
                {
                    try
                    {
                        var hidden=ids.Where(i=>!mv.IsObjectVisible(i)).ToArray();
                        if(hidden.Length!=0)mv.SetObjectsVisibility(hidden,true);
                    }
                    catch(Exception) { /* Selection can still succeed in the current view. */ }
                }
                app.Selection.SetSelectedObjects(ids);
                if(mv!=null)
                {
                    try {mv.ShowObjects(ids);}
                    catch(Exception) { /* Zoom is optional. */ }
                }
                var selected=new HashSet<int>(app.Selection.GetSelectedObjects()??new int[0]);
                shown=set.Count(selected.Contains);
                if(selected.SetEquals(set))return "Зависимые объекты выделены в 3D-виде.";
            }
            catch(Exception ex) {return "Не удалось подтвердить выделение в 3D. "+ex.Message;}
            return "В 3D выделено "+shown+" из "+ids.Length+". Проверьте видимость объектов.";
        }

        private void Run(object sender,EventArgs args)
        {
            if(busy)return;
            busy=true;
            try {Execute();}
            catch(Blocked b)
            {
                var message=(b.Recovery==null?"Разделение невозможно из-за зависимых элементов. ":"Не удалось применить рез. ")+
                    "Зависимых объектов — "+b.Ids.Length+
                    ".\n\n"+Highlight(app,b.Ids)+"\nID "+String.Join(", ",b.Ids.Take(20))+(b.Ids.Length>20?"…":"")+
                    "\n\n"+(b.Recovery??"Объект не изменён.")+(String.IsNullOrEmpty(b.Reason)?"":"\n"+b.Reason);
                MessageBox.Show(message,Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            catch(Exception ex)
            {
                MessageBox.Show(ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally {busy=false;}
        }
        private void Execute()
        {
            var view=app.ActiveView; var project=app.Project;
            ModelCut.Need(project!=null && view!=null && (view.Type==ViewType.ViewType_Level || view.Type==ViewType.ViewType_View3D),
                "Откройте 3D-вид или план уровня.");
            int viewId=view.Id;
            Guid modelId=project.Model.Id;
            var ids=app.Selection.GetSelectedObjects()??new int[0];
            var objects=project.Model.GetObjects();
            var lines=new List<IModelObject>();
            var selectedVoids=new List<int>();
            IModelObject item=null;
            foreach(int id in ids.Distinct())
            {
                var obj=objects.GetById(id);
                ModelCut.Need(obj!=null,"Один из объектов недоступен. Повторите выделение.");
                var type=obj.ObjectType;
                if(type==EntityTypes.Line3D) lines.Add(obj);
                else if(type==EntityTypes.Hole || type==EntityTypes.Opening)selectedVoids.Add(id);
                else
                {
                    ModelCut.Need(item==null && (type==EntityTypes.Floor || type==EntityTypes.Wall || type==EntityTypes.Beam),
                        "Выберите одну стену, балку или перекрытие. Линии реза можно выделить только вместе с перекрытием.");
                    item=obj;
                }
            }
            ModelCut.Need(item!=null,"Выберите стену, балку или перекрытие. Для перекрытия можно также выделить линии реза.");
            var deps=ModelCut.Dependents(item);
            if(deps.Length!=0 && item.ObjectType!=EntityTypes.Floor)throw new Blocked(deps);
            ModelCut.Need(selectedVoids.All(deps.Contains),"Выделите только перекрытие. Его отверстия определяются автоматически.");
            var cut=new ModelCut(project,app.Math,item,lines);
            using(var dlg=new CutDialog(cut.S))
                if(dlg.ShowDialog()!=DialogResult.OK)return;
            if(cut.S.Voids.Count>0 && MessageBox.Show(cut.S.Plan.Confirmation(),Title,
                MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            ModelCut.Need(app.Project!=null && app.Project.Model.Id==modelId && app.ActiveView!=null &&
                app.ActiveView.Id==viewId && new HashSet<int>(ids).SetEquals(app.Selection.GetSelectedObjects()??new int[0]),
                "Проект, вид или выделение изменились. Повторите команду.");
            var parts=cut.Execute();
            try {app.Selection.SetSelectedObjects(parts);}
            catch {MessageBox.Show("Разделение выполнено. Renga не смогла выделить результаты.",Title);}
        }
    }
}
