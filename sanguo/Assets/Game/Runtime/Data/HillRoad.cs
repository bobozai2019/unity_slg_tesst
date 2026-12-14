using System;
using UnityEngine;

namespace Sanguo.Data
{
    // Endpoints refer to the centres of 2x2 cells, not individual height vertices.
    [Serializable]
    public struct HillRoad
    {
        public int start, end;

        public Vector2 Foot => Point(start);
        public Vector2 Crest => Point(end);

        private static Vector2 Point(int i) => new(FourBiomesGrid.Left + 2 + 2*(i%528),
            FourBiomesGrid.Bottom + 2 + 2*(i/528));

        internal void Grade(byte[] source, byte[] heights, byte[] mask)
        {
            if (!TryGrade(source,heights,mask)) throw new InvalidOperationException("Hill road touches water");
        }

        // The bake uses scratch buffers because a rejected cut may have written part of its footprint.
        internal bool TryGrade(byte[] source, byte[] heights, byte[] mask)
        {
            const int width = 528;
            int x0=start%width, z0=start/width, x1=end%width, z1=end/width;
            int dx=x1-x0, dz=z1-z0;
            int steps=Math.Max(Math.Abs(dx),Math.Abs(dz));
            if (Math.Min(x0,x1)<3 || Math.Min(z0,z1)<3 || Math.Max(x0,x1)>=524 ||
                Math.Max(z0,z1)>=956 || steps<3 || steps>16 ||
                dx!=0 && dz!=0 && Math.Abs(dx)!=Math.Abs(dz))
                throw new InvalidOperationException("Invalid hill road");
            int Mean(int i) => (source[i]+source[i+1]+source[i+width]+source[i+width+1]+2)/4;
            int low=Mean(start), rise=Mean(end)-low;
            if (rise < 16 || rise > 8*steps) throw new InvalidOperationException("Invalid hill grade");
            // Integer projection gives identical decimetre heights at bake time and on device.
            int limit=2*(dx*dx+dz*dz);
            for (int z=Math.Min(z0,z1)-1; z<=Math.Max(z0,z1)+2; z++)
            for (int x=Math.Min(x0,x1)-1; x<=Math.Max(x0,x1)+2; x++)
            {
                int ax=2*(x-x0)-1, az=2*(z-z0)-1;
                int along=Math.Clamp(ax*dx+az*dz,0,limit);
                int rx=ax*limit-2*along*dx, rz=az*limit-2*along*dz;
                long distance=(long)rx*rx+(long)rz*rz;
                int sq=limit*limit;
                if (distance > 13L*sq) continue;
                int i=z*width+x;
                if (source[i]==0)
                {
                    // Only trim the outer verge. All vertices needed by the road must be dry.
                    if (distance<=8L*sq) return false;
                    continue;
                }
                heights[i]=(byte)(low+(rise*along+limit/2)/limit);
                mask[i]=(byte)(distance <= 2L*sq ? 255 : distance <= 5L*sq ? 132 : 28);
            }
            return true;
        }
    }
}
