using System;

// Filtering and steering happen on the ground plane, in model-space units.
// In the short direction of the plane a step projects to a much smaller
// screen distance. Use projected speed for decisions, actual stride for feet.
internal sealed class Pursuit
{
    public const double Radius=41.8;
    public V center,cursor,velocity,travel;
    public double yaw,turnRate,speed,screenSpeed,curb;
    public bool pivoting;
    double target,rotationGoal,turnSpeed,reverse,swerve,spinSign;
    V previous,lag,drag,chaseVel;
    double spring,torque;
    readonly V[] recent=new V[64];
    readonly double[] times=new double[64];
    int count,index;

    public static V Forward(double angle){return new V(Math.Sin(angle),0,Math.Cos(angle));}
    public static V Right(double angle){return new V(Math.Cos(angle),0,-Math.Sin(angle));}
    public static double Visible(V v)
    {
        return Math.Sqrt(v.x*v.x+v.z*v.z*Axes.Below*Axes.Below);
    }
    public void Reset(V point)
    {
        index=count=0; yaw=target=-Math.PI/4;
        center=point-Forward(yaw)*Radius;
        cursor=previous=point;
        turnRate=speed=screenSpeed=curb=reverse=swerve=spinSign=spring=torque=0;
        velocity=travel=lag=drag=inertia=chaseVel=new V();pivoting=backing=false;
    }
    public void Pivot(double to,double rate)
    {
        pivoting=true;rotationGoal=to;turnSpeed=rate;
    }
    public double RestDirection(double left,double right,double top,double bottom)
    {
        V curGoal=cursor-Forward(yaw)*Radius;
        double curMargin=Math.Min(curGoal.x-left,right-curGoal.x);
        double curVertical=Math.Min((curGoal.z-top)*Axes.Below-62,(bottom-curGoal.z)*Axes.Below);
        // Keep the natural arrival heading whenever inside screen margins and
        // not facing directly away from the viewer (avoid formulaic forced spins).
        if(curMargin>=20 && curVertical>=0 && Math.Cos(yaw)>=-.50)
            return yaw;
        double prefer=yaw>=0?.88:-.88;
        double best=yaw,score=double.PositiveInfinity;
        for(int i=-20;i<=20;i++)
        {
            double a=Math.PI*i*.05;
            V goal=cursor-Forward(a)*Radius;
            double margin=Math.Min(goal.x-left,right-goal.x);
            double vertical=Math.Min((goal.z-top)*Axes.Below-62,(bottom-goal.z)*Axes.Below);
            double backPenalty=Math.Cos(a)<-.45?4*Math.Abs(Math.Cos(a)+.45):0;
            double cost=Math.Abs(Ease.Delta(a-yaw))+1.2*Math.Abs(Ease.Delta(a-prefer))+backPenalty;
            cost+=.06*Math.Max(0,20-margin)+(vertical<0?50:0);
            if(cost<score){score=cost;best=a;}
        }
        return best;
    }
    public void Observe(V pointer,double time)
    {
        if(count==0 || (pointer-cursor).Squared>.0001)
        {
            index=(index+1)%recent.Length;
            times[index]=time;recent[index]=pointer;
            count=Math.Min(count+1,recent.Length);
        }
        cursor=pointer;velocity=new V();
        if(count>1)
        {
            int a=index;
            double start=time-.05;
            for(int n=1;n<count && times[a]>start;n++)a=(a+recent.Length-1)%recent.Length;
            V anchor=recent[a];
            if(times[a]<start && a!=index)
            {
                int b=(a+1)%recent.Length;
                double period=times[b]-times[a];
                anchor=period>.12?recent[b]:V.Mix(anchor,recent[b],(start-times[a])/Math.Max(.001,period));
            }
            velocity=(cursor-anchor)*20;
        }
        screenSpeed=Visible(velocity);
    }

    public V ChaseVelocity { get { return chaseVel; } }
    public void LandAt(V position,double facing,V carryVel)
    {
        center=position;
        yaw=target=facing;
        turnRate=0;
        chaseVel=carryVel;
        speed=carryVel.Length;
        V normal=Forward(yaw);
        curb=speed*Math.Sqrt(normal.x*normal.x+.72*.72*normal.z*normal.z);
        pivoting=backing=false;
    }
    bool backing;
    public void Follow(V goal,V lead,double dt,bool freeze,bool brake,bool fastReturn)
    {
        V origin=center;
        if(!freeze)
        {
            int steps=Math.Max(1,(int)Math.Ceiling(dt/.006));
            double h=dt/steps;
            for(int n=1;n<=steps;n++)
            {
                V point=V.Mix(previous,goal,(double)n/steps);
                V ray=point-center;
                double distance=ray.Length;
                double pace=Visible(lead);
                if(reverse>7&&pace>110&&!brake&&!pivoting)backing=true;
                if(pace<70||brake||ray.Dot(lead)>.3*Radius*lead.Length)backing=false;
                V anticipation=lead*(.045+.060*Ease.Ramp(pace,150,420));
                if(anticipation.Squared>Radius*Radius*2.56)
                    anticipation=anticipation.Unit(V.Z)*(1.6*Radius);
                V aim=ray+anticipation;
                if(pivoting)
                {
                    double gap=Ease.Delta(rotationGoal-target);
                    target+=Ease.Bound(gap,-turnSpeed*h,turnSpeed*h);
                }
                else if(backing)
                    target=Math.Atan2(lead.x,lead.z);
                else if(!brake&&aim.Length>Radius*(.45-.25*Ease.Ramp(pace,150,420)))
                    target=Math.Atan2(aim.x,aim.z);

                // Damped heading with a stable choice of side through a U-turn.
                double sprint=Ease.Ramp(pace,280,850);
                double angle=Ease.Delta(target-yaw);
                if(Math.Abs(angle)>2.6&&spinSign==0)spinSign=Math.Sin(yaw)>0?-1:1;
                if(Math.Abs(angle)>2.4&&spinSign!=0&&Math.Sign(angle)!=spinSign)
                    angle+=Ease.Tau*spinSign;
                else spinSign=Math.Abs(angle)>.6?Math.Sign(angle):0;
                double kTurn=Ease.Mix(441,540,sprint), dTurn=Ease.Mix(42,46,sprint), maxTurn=Ease.Mix(17,22,sprint);
                turnRate=Ease.Bound(turnRate+h*(kTurn*angle-dTurn*turnRate),-maxTurn,maxTurn);
                yaw=Ease.Delta(yaw+h*turnRate);
                V front=Forward(yaw);
                if(pivoting)
                {
                    V step=ray-front*Radius;
                    center+=step*Math.Min(1,700*h/Math.Max(.0001,step.Length));
                    chaseVel=new V();
                    continue;
                }

                // Multi-tier autonomous physical chasing:
                //   - Close range (outside <= ~100): calm, unhurried walk (<170)
                //   - Medium/far range: smooth acceleration into energetic sprint/gallop (up to ~1080)
                //   - Smooth deceleration back to walk -> idle when closing in on cursor
                if(distance>Radius)
                {
                    double outside=distance-Radius;
                    double far=Ease.Ramp(outside,80,250);
                    double brisk=Ease.Ramp(pace,185,255)*Ease.Ramp(outside,24,54);
                    double runBlend=fastReturn?1:Math.Max(far,brisk);
                    double walkCap=Ease.Mix(55,166,Ease.Ramp(outside,4,65));
                    double runCap=fastReturn?960:Ease.Mix(285,980,Ease.Ramp(outside,80,360));
                    double desiredSpeed=Ease.Mix(walkCap,runCap,runBlend);
                    if(runBlend>.15)desiredSpeed=Math.Min(1080,desiredSpeed+pace*.18*runBlend);
                    V desiredVel=ray*(desiredSpeed/Math.Max(.0001,distance));
                    double accelRate=fastReturn?30:Ease.Mix(11,24,runBlend);
                    chaseVel=V.Mix(chaseVel,desiredVel,Ease.Follow(accelRate,h));
                    center+=chaseVel*h;
                    ray=point-center;distance=ray.Length;
                }
                else
                {
                    chaseVel=V.Mix(chaseVel,new V(),Ease.Follow(20,h));
                    center+=chaseVel*h;
                    ray=point-center;distance=ray.Length;
                }

                // When the cursor reverses over a shoulder, step sideways and
                // turn. Pushing the whole body backwards looks like skating.
                double alignment=distance<.45*Radius?1:Ease.Ramp(ray.Dot(front)/Math.Max(.001,distance),-.1,.7);
                V error=ray-front*Radius;
                double along=lead.Dot(front);
                double walkBack=Ease.Ramp(pace,4,13)*Ease.Ramp(pace,125,95);
                if(error.Squared>.000001 && distance<=Radius+4)
                {
                    double rest=210*alignment*(1-.90*Ease.Ramp(pace,260,700))*(backing?.15:1);
                    double limit=rest*h/Math.Max(.0001,Visible(error));
                    double weight=1-.85*walkBack*Ease.Ramp(-along,4,25);
                    center+=error*(weight*Math.Min(Ease.Follow(1/.06,h),limit));
                }
                if(along<-4 && distance<=Radius+14)
                {
                    reverse=Math.Min(60,reverse-along*h*Visible(front));
                    V right=Right(yaw);
                    double side=lead.Dot(right);
                    if(reverse<10 && Math.Abs(side)>.3*lead.Length)swerve=Math.Sign(side);
                    else if(swerve==0)swerve=front.x>0?1:-1;
                    center+=right*(swerve*h*Math.Min(430,-5.5*along*walkBack));
                }
                else
                {
                    reverse=Math.Max(0,reverse-h*(40+Math.Max(0,along)));
                    if(reverse==0)swerve=0;
                }
            }
        }
        else
        {
            turnRate*=Math.Exp(-dt*20);
            chaseVel=new V();
        }
        if(pivoting && Math.Abs(Ease.Delta(yaw-rotationGoal))<.03)
        {
            pivoting=false;
            target=yaw;
        }
        previous=goal;
        travel=(center-origin)/Math.Max(.001,dt);
        V tangent=Right(yaw),normal=Forward(yaw);
        double v=travel.Dot(normal),sideway=.45*travel.Dot(tangent);
        speed=Ease.Mix(speed,Math.Sqrt(v*v+sideway*sideway),Ease.Follow(1/.045,dt));
        curb=speed*Math.Sqrt(normal.x*normal.x+.72*.72*normal.z*normal.z);
    }

    public void Sway(ref Posture pose,double dt,double influence)
    {
        // Secondary motion rides on acceleration, with the tail dragging a
        // fraction of a beat behind the shoulders.
        int n=Math.Max(2,(int)Math.Ceiling(dt/.010));
        double h=dt/n;
        for(int i=0;i<n;i++)
        {
            lag=V.Mix(lag,travel,Ease.Follow(1/.03,h));
            inertia+=((lag-drag)*300-inertia*17)*h;drag+=inertia*h;
            torque+=((turnRate*.075-spring)*210-torque*18)*h;
            spring+=torque*h;
        }
        V recoil=drag-lag;
        double lean=Ease.Bound(recoil.Dot(Forward(yaw))*.02,-6,6)*influence;
        double bank=Ease.Bound(recoil.Dot(Right(yaw))*.016,-4,4)*influence;
        pose.hips+=new V(.3*bank,0,.4*lean);
        pose.chest+=new V(.6*bank,-.15*Math.Abs(lean),.8*lean);
        pose.head+=new V(1.1*bank,-.3*Math.Abs(lean),1.35*lean);
        pose.look+=new V(0,.022*lean,-.02*bank);
        pose.earL+=.02*Math.Max(0,-lean);pose.earR+=.02*Math.Max(0,-lean);
        double w=Ease.Bound(spring,-.75,.75)*influence;
        pose.tailSide-=.6*w;pose.hook-=1.5*w;
        pose.bend+=Ease.Bound(.05*lean,-.3,.3);
    }
    V inertia;
}
