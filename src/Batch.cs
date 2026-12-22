using System.Collections.Generic;
using System.Linq;

namespace AnirPC
{
    sealed class BatchPlan
    {
        public readonly List<CatalogRow> Eligible=new List<CatalogRow>();
        public int Skipped, Already;
    }
    static class Batch
    {
        public static BatchPlan PlanBlock(IEnumerable<CatalogRow> rows)
        {
            var plan=new BatchPlan();
            foreach(var row in rows??Enumerable.Empty<CatalogRow>())
            {
                if(row==null) continue;
                if(row.Directions==3) { plan.Already++; continue; }
                if(row.Sid!=null||row.CanBlock) plan.Eligible.Add(row); else plan.Skipped++;
            }
            return plan;
        }
        public static BatchPlan PlanUnblock(IEnumerable<CatalogRow> rows)
        {
            var plan=new BatchPlan();
            foreach(var row in rows??Enumerable.Empty<CatalogRow>())
            {
                if(row==null) continue;
                if(row.Directions==0) { plan.Already++; continue; }
                if(row.Sid!=null||row.CanBlock) plan.Eligible.Add(row); else plan.Skipped++;
            }
            return plan;
        }
        public static List<ProcRow> PlanProcesses(IEnumerable<ProcRow> rows,bool elevated)
        {
            return (rows??Enumerable.Empty<ProcRow>()).Where(r=>r!=null&&elevated&&r.Manage).ToList();
        }
    }
}
