using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

internal sealed partial class Cat
{
    const int Width=210,Height=198,X0=105,Y0=139;
    readonly int w,h,samples,radius;
    readonly float[] depth;
    readonly byte[] parts;
    readonly int[] pixels,rim,integral;
    readonly Bitmap surface;
    int xMin,xMax,yMin,yMax;
    int prevYMin,prevYMax;

    public Cat(int density)
    {
        samples=density;w=Width*samples;h=Height*samples;
        depth=new float[w*h];parts=new byte[w*h];pixels=new int[w*h];integral=new int[w*h];
        surface=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
        radius=(int)Math.Round(3.15*samples);
        rim=new int[radius+1];
        for(int i=0;i<=radius;i++)rim[i]=(int)Math.Round(Math.Sqrt(radius*radius-i*i));
        prevYMin=h;prevYMax=-1;
    }
    public void Dispose()
    {
        surface.Dispose();
        DisposeAccents();
    }
    void Clear()
    {
        if(prevYMin<=prevYMax)
        {
            int pTop=Math.Max(0,prevYMin);
            int pBot=Math.Min(h-1,prevYMax);
            Array.Clear(parts,pTop*w,(pBot-pTop+1)*w);
            int cTop=Math.Max(0,prevYMin-radius);
            int cBot=Math.Min(h-1,prevYMax+radius);
            Array.Clear(pixels,cTop*w,(cBot-cTop+1)*w);
        }
        xMin=w;yMin=h;xMax=yMax=0;
    }
    void Round(V center,double size,int part)
    {
        double y=center.Dot(Axes.Camera.up)-p.offset.y;
        if(y<size-.3 && part<Tail)
        {
            double fraction=Ease.Bound(y/size,.24,1);
            double r=size*Math.Pow(fraction,.26);
            Oval(center,Axes.Camera,r,size*fraction,r,part);
        }
        else Ball(center,(float)size,part);
    }

    // Intersect camera rays with an oriented ellipsoid. Precompute the
    // quadratic coefficients once per joint and keep only the nearest sample.
    void Oval(V center, Axes axes, double a, double b, double c, int part)
    {
        V u = axes.side * (1 / a), v = axes.up * (1 / b), q = axes.nose * (1 / c);
        float xx = (float)(u.x * u.x + v.x * v.x + q.x * q.x);
        float yy = (float)(u.y * u.y + v.y * v.y + q.y * q.y);
        float zz = (float)(u.z * u.z + v.z * v.z + q.z * q.z);
        float xy = (float)(u.x * u.y + v.x * v.y + q.x * q.y);
        float xz = (float)(u.x * u.z + v.x * v.z + q.x * q.z);
        float yz = (float)(u.y * u.z + v.y * v.z + q.y * q.z);
        Span(center, (float)Math.Max(a, Math.Max(b, c)), part,
            xx - xz * xz / zz, yy - yz * yz / zz, 2 * (xy - xz * yz / zz), -xz / zz, -yz / zz, 1 / zz);
    }
    void Ball(V center, float size, int part)
    {
        float cx = (float)((center.x + X0) * samples - .5f), cy = (float)((center.y + Y0) * samples - .5f);
        float rs = size * samples;
        int x0 = Math.Max(radius + 1, (int)(cx - rs)), x1 = Math.Min(w - radius - 2, (int)(cx + rs));
        int y0 = Math.Max(radius + 1, (int)(cy - rs)), y1 = Math.Min(h - radius - 2, (int)(cy + rs));
        if (x0 > x1 || y0 > y1) return;
        xMin = Math.Min(xMin, x0);
        xMax = Math.Max(xMax, x1);
        yMin = Math.Min(yMin, y0);
        yMax = Math.Max(yMax, y1);
        float k = 1f / samples;
        float r2 = size * size;
        float invR2 = 1f / r2;
        float cz = (float)center.z;
        byte partByte = (byte)part;
        byte[] parts = this.parts;
        float[] depth = this.depth;
        for (int y = y0; y <= y1; y++)
        {
            float dy = (y - cy) * k;
            float line = 1f - invR2 * dy * dy;
            if (line <= 0f) continue;
            float half = (float)Math.Sqrt(line * r2) * samples;
            int rx0 = Math.Max(x0, (int)Math.Floor(cx - half));
            int rx1 = Math.Min(x1, (int)Math.Ceiling(cx + half));
            int i = y * w + rx0;
            for (int x = rx0; x <= rx1; x++, i++)
            {
                float dx = (x - cx) * k;
                float inside = line - dx * (invR2 * dx);
                if (inside <= 0f) continue;
                float zSq = inside * r2;
                if (parts[i] != 0)
                {
                    float dz = depth[i] - cz;
                    if (dz >= 0f && zSq <= dz * dz) continue;
                }
                float z = cz + (float)Math.Sqrt(zSq);
                if (parts[i] != 0 && z <= depth[i]) continue;
                parts[i] = partByte;
                depth[i] = z;
            }
        }
    }
    void Span(V center, float r, int part, float xx, float yy, float xy, float zx, float zy, float zz)
    {
        float cx = (float)((center.x + X0) * samples - .5f), cy = (float)((center.y + Y0) * samples - .5f);
        float rx = r, ry = r;
        float det = xx * yy - .25f * xy * xy;
        if (det > 1e-8f)
        {
            rx = Math.Min(r, (float)Math.Sqrt(yy / det));
            ry = Math.Min(r, (float)Math.Sqrt(xx / det));
        }
        int x0 = Math.Max(radius + 1, (int)(cx - rx * samples)), x1 = Math.Min(w - radius - 2, (int)(cx + rx * samples));
        int y0 = Math.Max(radius + 1, (int)(cy - ry * samples)), y1 = Math.Min(h - radius - 2, (int)(cy + ry * samples));
        if (x0 > x1 || y0 > y1) return;
        xMin = Math.Min(xMin, x0);
        xMax = Math.Max(xMax, x1);
        yMin = Math.Min(yMin, y0);
        yMax = Math.Max(yMax, y1);
        float k = 1f / samples;
        float inv2xx = .5f / xx;
        float cz = (float)center.z;
        byte partByte = (byte)part;
        byte[] parts = this.parts;
        float[] depth = this.depth;
        for (int y = y0; y <= y1; y++)
        {
            float dy = (y - cy) * k;
            float line = 1 - yy * dy * dy;
            float skew = dy * xy;
            float disc = skew * skew + 4f * xx * line;
            if (disc <= 0f) continue;
            float mid = -skew * inv2xx;
            float half = (float)Math.Sqrt(disc) * inv2xx;
            int rx0 = Math.Max(x0, (int)Math.Floor(cx + (mid - half) * samples));
            int rx1 = Math.Min(x1, (int)Math.Ceiling(cx + (mid + half) * samples));
            float z0 = cz + dy * zy;
            int i = y * w + rx0;
            for (int x = rx0; x <= rx1; x++, i++)
            {
                float dx = (x - cx) * k, inside = line - dx * (xx * dx + skew);
                if (inside <= 0)
                    continue;
                float zBase = z0 + dx * zx;
                float zSq = inside * zz;
                if (parts[i] != 0)
                {
                    float dz = depth[i] - zBase;
                    if (dz >= 0f && zSq <= dz * dz)
                        continue;
                }
                float z = zBase + (float)Math.Sqrt(zSq);
                if (parts[i] != 0 && z <= depth[i])
                    continue;
                parts[i] = partByte;
                depth[i] = z;
            }
        }
    }
    // Grow the union of all parts once, so the white keyline never cuts
    // across a shoulder, the base of the tail, or a moving front paw.
    // Because every solid pixel is overwritten in Paint(), dilating only the
    // 4-connected silhouette boundary produces the exact same exterior outline
    // while avoiding interior overdraw.
    void Outline(int color)
    {
        byte[] parts = this.parts;
        int[] pixels = this.pixels;
        int[] rim = this.rim;
        int w = this.w, r = this.radius;
        for (int y = yMin; y <= yMax; y++)
        {
            int row = y * w;
            for (int x = xMin; x <= xMax;)
            {
                int idx = row + x;
                if (parts[idx] == 0 || (parts[idx - 1] != 0 && parts[idx + 1] != 0 && parts[idx - w] != 0 && parts[idx + w] != 0))
                {
                    x++;
                    continue;
                }
                int lo = x;
                x++;
                while (x <= xMax)
                {
                    int nx = row + x;
                    if (parts[nx] == 0 || (parts[nx - 1] != 0 && parts[nx + 1] != 0 && parts[nx - w] != 0 && parts[nx + w] != 0))
                        break;
                    x++;
                }
                for (int j = -r; j <= r; j++)
                {
                    int d = rim[Math.Abs(j)], offset = row + j * w;
                    int end = offset + x + d;
                    for (int i = offset + lo - d; i < end; i++)
                        pixels[i] = color;
                }
            }
        }
    }

    // Round the union (in particular ears, cheeks and folded legs) at model
    // scale. Filter the coverage only, never blur a marking into another part.
    void Soften()
    {
        int d=(int)Math.Round(2.05*samples);
        int left=xMin-d-1, right=xMax+d,top=yMin-d-1,bottom=yMax+d;
        int[] integral = this.integral;
        byte[] parts = this.parts;
        float[] depth = this.depth;
        int w = this.w;
        Array.Clear(integral,top*w+left,right-left+1);
        for(int y=top+1;y<=bottom;y++)
        {
            int sum=0;
            int row=y*w;
            integral[row+left]=0;
            for(int i=row+left+1,end=row+right;i<=end;i++)
            {
                if(parts[i]!=0)sum++;
                integral[i]=sum+integral[i-w];
            }
        }
        int low=(int)(.472*(2*d+1)*(2*d+1)), up=w*(d+1), down=w*d;
        for(int y=yMin;y<=yMax;y++)
        {
            for(int i=y*w+xMin,end=y*w+xMax;i<=end;i++)
            {
                int score=integral[i+down+d]-integral[i+down-d-1]-integral[i-up+d]+integral[i-up-d-1];
                if(score<low){parts[i]=0;continue;}
                if(parts[i]!=0)continue;
                for(int n=1;n<=d;n++)
                {
                    int j=parts[i+n]!=0?i+n:parts[i+w*n]!=0?i+w*n:parts[i-n]!=0?i-n:i-w*n;
                    if(parts[j]==0)continue;
                    parts[i]=parts[j];depth[i]=depth[j];break;
                }
            }
        }
    }
    bool Crease(int a,int b)
    {
        int i=parts[a], j=parts[b];
        if(j==0 || i==j || j==Ear || i==Ear || (i>=Tail && j>=Tail))return false;
        if(i>=Leg && i<Tail && j>=Leg && j<Tail && (i-Leg)%4==(j-Leg)%4)return false;
        return depth[a]>depth[b]+4;
    }
    void ShadeRows(int rowStart, int rowEnd, float k, int gap, float nz)
    {
        byte[] parts = this.parts;
        float[] depth = this.depth;
        int[] pixels = this.pixels;
        int w = this.w, gapW = gap * w, xMin = this.xMin, xMax = this.xMax, seam = this.seam;
        for(int row=rowStart;row<=rowEnd;row++)
        {
            double y=(row+.5)*k-Y0;
            for(int x=xMin,i=row*w+xMin;x<=xMax;x++,i++)
            {
                int id=parts[i];
                if(id==0) continue;
                float zc=depth[i];
                float zl=(parts[i-1]!=0&&Math.Abs(depth[i-1]-zc)<3.5f)?depth[i-1]:zc;
                float zr=(parts[i+1]!=0&&Math.Abs(depth[i+1]-zc)<3.5f)?depth[i+1]:zc;
                float zu=(parts[i-w]!=0&&Math.Abs(depth[i-w]-zc)<3.5f)?depth[i-w]:zc;
                float zd=(parts[i+w]!=0&&Math.Abs(depth[i+w]-zc)<3.5f)?depth[i+w]:zc;
                float dzx=zr-zl, dzy=zd-zu;
                float inv=(float)(1.0/Math.Sqrt(dzx*dzx+dzy*dzy+nz*nz));
                // Soft top-front-left studio key light (positive on crown/cheeks, negative under chin/belly).
                double shade=(.24*dzx+.62*dzy+.74*nz)*inv-.58;
                int color=Pigment(new V((x+.5)*k-X0,y,zc),id,shade);
                if(id!=Trunk && id!=Ear && (Crease(i,i+gap)||Crease(i,i-gap)||Crease(i,i+gapW)||Crease(i,i-gapW)))
                    color=seam;
                pixels[i]=color;
            }
        }
    }
    void Paint(Graphics g)
    {
        if(xMin>xMax || yMin>yMax)
        {
            prevYMin=h;prevYMax=-1;
            return;
        }
        prevYMin=yMin;prevYMax=yMax;
        Soften();
        Outline(border);
        float k=1f/samples;
        int gap=Math.Max(1,(int)Math.Round(.6*samples));
        float nz=2f*k;
        int rows=yMax-yMin+1;
        int procs=Environment.ProcessorCount;
        if(procs>1 && rows>=96 && rows*(xMax-xMin+1)>=45000)
        {
            int chunks=Math.Min(procs,Math.Max(2,rows/32));
            int per=(rows+chunks-1)/chunks;
            int yStart=yMin, yEnd=yMax;
            Parallel.For(0,chunks,c =>
            {
                int r0=yStart+c*per;
                if(r0>yEnd) return;
                int r1=Math.Min(yEnd,r0+per-1);
                ShadeRows(r0,r1,k,gap,nz);
            });
        }
        else
        {
            ShadeRows(yMin,yMax,k,gap,nz);
        }
        var rect=new Rectangle(0,0,w,h);
        var map=surface.LockBits(rect,ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try
        {
            int start=Math.Max(0,yMin-radius-5*samples)*w;
            int end=Math.Min(h,yMax+radius+5*samples)*w;
            Marshal.Copy(pixels,start,IntPtr.Add(map.Scan0,start*4),end-start);
        }
        finally{surface.UnlockBits(map);}
        int top=Math.Max(0,(yMin-radius)/samples);
        int bottom=Math.Min(Height,(yMax+radius+samples)/samples);
        g.DrawImage(surface,new RectangleF(-X0,top-Y0,Width,bottom-top),new RectangleF(0,top*samples,w,(bottom-top)*samples),GraphicsUnit.Pixel);
    }
}
