namespace AxisLab.Core;

public sealed partial class ProjectStore
{
    sealed class Instrument
    {
        public double Speed;
        public bool Input,Closed;
        public Guid? Part;
        public uint Edges;
        public Guid? Owner;
        public long Heartbeat;
        public uint Counter;
    }
    sealed class DynamicPart(Guid id,int serial,string typeId,DeviceParameters parameters,RigidTransform world)
    {
        public Guid Id=id;
        public int Serial=serial;
        public string TypeId=typeId;
        public DeviceParameters Parameters=parameters;
        public RigidTransform World=world;
        public string State="OnBelt";
        public int? SlotIndex;
    }
    readonly Dictionary<Guid,Instrument> instruments=[];
    readonly Dictionary<Guid,RigidTransform> partWorld=[];
    readonly Dictionary<Guid,(Guid Gripper,RigidTransform Relative)> held=[];
    readonly Dictionary<Guid,DynamicPart> dynamicParts=[];
    readonly Dictionary<int,Guid> stationSlots=[];
    readonly Dictionary<Guid,Guid> rejectedParts=[]; // part ID -> conveyor ID
    readonly HashSet<Guid> ejectedStaticParts=[];
    readonly List<CameraTriggerEvent> triggerEvents=[];
    readonly Random feederRandom=new(20261130);
    long triggerSequence;
    Guid flowOwner=Guid.NewGuid();
    uint flowHeartbeat;
    string flowStatus="Idle",flowMessage="尚未启动工作单元";
    string? flowError;
    int flowIndex;
    double flowElapsed,stepElapsed;
    bool stepStarted;
    uint flowSensorBaseline;
    long flowTrigger;
    Guid? flowCommand;
    int cycleCount,okCount,ngCount,spawnedCount,nextPartSerial;
    int? activeStationSlot;
    bool stepMode,pauseRequested;
    readonly Dictionary<Guid,double> pausedBelts=[];
    uint visionRequestId,visionNextRequest;
    long visionTriggerSequence;
    Guid? visionFrameId;
    string visionStatus="Idle";
    string? visionError,visionMessage;
    VisionResult? visionResult;
    bool visionConsumed;
    void ResetVision(){visionRequestId=0;visionTriggerSequence=0;visionFrameId=null;visionStatus="Idle";visionError=null;visionMessage=null;visionResult=null;visionConsumed=false;}
    void ResetFlowCounters(){cycleCount=0;okCount=0;ngCount=0;stepMode=false;pauseRequested=false;activeStationSlot=null;pausedBelts.Clear();}
    VisionHandshakeState VisionSnapshot()=>new(visionStatus,visionRequestId,visionTriggerSequence,visionFrameId,visionError,visionMessage,visionResult);
    public VisionHandshakeState GetVisionHandshake(){lock(gate)return VisionSnapshot();}
    static bool Pickable(Device d)=>d.TypeId is "material.workpiece" or "vision.orientedPart";
    Instrument InstrumentAt(Guid id)=>instruments.TryGetValue(id,out var value)?value:instruments[id]=new();
    void ReconcileIndustrial(bool reset)
    {
        if(!reset){flowStatus="Idle";flowIndex=0;flowError=null;flowMessage="工作单元待机";ResetFlowCounters();ResetVision();}
        if(reset){instruments.Clear();partWorld.Clear();held.Clear();dynamicParts.Clear();stationSlots.Clear();rejectedParts.Clear();ejectedStaticParts.Clear();triggerEvents.Clear();spawnedCount=0;nextPartSerial=0;flowStatus="Idle";flowMessage="工作单元待机";flowIndex=0;flowElapsed=0;flowError=null;ResetFlowCounters();ResetVision();}
        var ids=project.Devices.Select(d=>d.Id).ToHashSet();
        foreach(var id in instruments.Keys.Where(id=>!ids.Contains(id)).ToArray())instruments.Remove(id);
        foreach(var id in partWorld.Keys.Where(id=>!ids.Contains(id)).ToArray())partWorld.Remove(id);
        ejectedStaticParts.RemoveWhere(id=>!ids.Contains(id));
        foreach(var id in rejectedParts.Keys.Where(id=>!ids.Contains(rejectedParts[id])||!ids.Contains(id)&&!dynamicParts.ContainsKey(id)).ToArray())
            rejectedParts.Remove(id);
        foreach(var id in held.Keys.Where(id=>!ids.Contains(id)&&!dynamicParts.ContainsKey(id)||!ids.Contains(held[id].Gripper)).ToArray())held.Remove(id);
        foreach(var s in instruments.Values)if(s.Part.HasValue&&!ids.Contains(s.Part.Value)&&!dynamicParts.ContainsKey(s.Part.Value))s.Part=null;
    }
    void EnsureIndustrialIdle()
    {
        if(flowStatus is "Running" or "Paused"||instruments.Values.Any(s=>s.Speed!=0))throw new DomainException("CellActive","工作单元或传送带正在运行或已暂停，请先停止。",409);
    }
    static void ValidateIndustrial(ProjectDocument doc)
    {
        var byId=doc.Devices.ToDictionary(d=>d.Id);
        bool Type(Guid? id,string type)=>id is null||byId.TryGetValue(id.Value,out var d)&&d.TypeId==type;
        foreach(var d in doc.Devices)
        {
            if(d.Conveyor is not null&&(d.TypeId!="mechanism.conveyor"||!double.IsFinite(d.Conveyor.Speed)||d.Conveyor.Speed is <=0 or >1000))throw new DomainException("InvalidInstrument","传送带速度须大于 0 且不超过 1000 mm/s。");
            if(d.Gripper is not null&&(d.TypeId!="tool.gripper"||!double.IsFinite(d.Gripper.GraspRange)||d.Gripper.GraspRange is <=0 or >100))throw new DomainException("InvalidInstrument","夹爪捕获范围须大于 0 且不超过 100 mm。");
            if(d.Photoelectric is not null&&(d.TypeId!="sensor.photoelectric"||!Type(d.Photoelectric.CameraId,"camera.pinhole")||!Type(d.Photoelectric.StopConveyorId,"mechanism.conveyor")))throw new DomainException("InvalidInstrument","光电绑定的相机或传送带无效。");
        }
        var f=doc.CellSequence;if(f is null)return;
        if(f.Id==Guid.Empty||string.IsNullOrWhiteSpace(f.Name)||f.Name.Length>80||!byId.TryGetValue(f.RobotId,out var robot)||robot.Robot is null||
            !Type(f.ConveyorId,"mechanism.conveyor")||!Type(f.SensorId,"sensor.photoelectric")||!Type(f.GripperId,"tool.gripper")||!Type(f.CameraId,"camera.pinhole")||
            f.Steps is null||f.Steps.Length is <1 or >64||!double.IsFinite(f.SpeedPercent)||f.SpeedPercent is <=0 or >100||f.MaxCycles is <0 or >999)throw new DomainException("InvalidCellSequence","工作单元设备、步骤、循环次数或速度无效。");
        if(f.Feeder is not null&&(!double.IsFinite(f.Feeder.RandomY)||f.Feeder.RandomY is <0 or >200||!double.IsFinite(f.Feeder.RandomRz)||f.Feeder.RandomRz is <0 or >180||!double.IsFinite(f.Feeder.MinGap)||f.Feeder.MinGap is <0 or >200))
            throw new DomainException("InvalidCellSequence","自动供料随机偏移或最小间距参数无效。");
        if(f.Station is not null&&(f.Station.Rows is <1 or >8||f.Station.Cols is <1 or >8||!double.IsFinite(f.Station.PitchX)||f.Station.PitchX is <10 or >500||!double.IsFinite(f.Station.PitchY)||f.Station.PitchY is <10 or >500))
            throw new DomainException("InvalidCellSequence","多工位料盘行列数或间距无效。");
        var grip=byId[f.GripperId];if(grip.ParentId!=robot.Id||grip.AttachmentFrameId!="tool")throw new DomainException("InvalidCellSequence","夹爪必须挂载到本流程机器人的 TCP。");
        var labels=new HashSet<string>(StringComparer.Ordinal);
        foreach(var step in f.Steps){
            if(step is null)throw new DomainException("InvalidCellSequence","步骤不能为空。");
            if(!string.IsNullOrWhiteSpace(step.Label)){
                var lbl=step.Label.Trim();if(lbl.Length>32||!labels.Add(lbl))throw new DomainException("InvalidCellSequence","步骤标签重复或超过 32 字符："+lbl);
            }
        }
        foreach(var step in f.Steps)
        {
            if(string.IsNullOrWhiteSpace(step.Name)||!double.IsFinite(step.Value)||!double.IsFinite(step.Timeout)||step.Timeout is <=0 or >300)throw new DomainException("InvalidCellSequence","步骤名称、数值或超时无效。");
            var hasTarget=!string.IsNullOrWhiteSpace(step.TargetLabel);
            if(hasTarget&&!labels.Contains(step.TargetLabel!.Trim()))throw new DomainException("InvalidCellSequence","跳转目标标签不存在："+step.TargetLabel);
            var valid=step.Action switch{
                "Conveyor"=>step.DeviceId==f.ConveyorId&&step.Value is >=0 and <=1000,
                "SpawnPart"=>step.DeviceId==f.ConveyorId,
                "WaitSensor"=>step.DeviceId==f.SensorId,
                "WaitIo"=>(step.DeviceId==f.SensorId||step.DeviceId==f.GripperId)&&step.Value is 0 or 1,
                "WaitCapture"=>step.DeviceId==f.CameraId,
                "WaitVision"=>step.DeviceId==f.CameraId,
                "Grip"=>step.DeviceId==f.GripperId&&step.Value is 0 or 1,
                "MoveTeach"=>doc.TeachPoints!.Any(p=>p.Id==step.PointId&&p.RobotId==f.RobotId),
                "MoveVision"=>doc.TeachPoints!.Any(p=>p.Id==step.PointId&&p.RobotId==f.RobotId)&&step.Value is >=-500 and <=500,
                "MoveStation"=>f.Station is not null&&doc.TeachPoints!.Any(p=>p.Id==step.PointId&&p.RobotId==f.RobotId)&&step.Value is >=-500 and <=500,
                "Delay"=>step.Value is >=0 and <=60,
                "Jump"=>hasTarget,
                _=>false};
            if(!valid)throw new DomainException("InvalidCellSequence","步骤动作、设备、示教点或跳转标签不匹配。");
        }
    }
    Device PersistPart(Device d)
    {
        if(!Pickable(d)||ejectedStaticParts.Contains(d.Id)||!partWorld.ContainsKey(d.Id)&&!held.ContainsKey(d.Id))return d;
        var runtime=BuildRuntime();var world=new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==d.Id).World.Matrix);
        var parent=d.ParentId.HasValue?new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==d.ParentId).World.Matrix):RigidTransform.Identity;
        return d with{Transform=parent.Inverse().Then(world).Frame().Pose};
    }
    IndustrialState[] InstrumentSnapshot()=>project.Devices.Where(d=>d.Conveyor is not null||d.Gripper is not null||d.Photoelectric is not null).Select(d=>{
        var s=InstrumentAt(d.Id);return new IndustrialState(d.Id,s.Speed!=0,s.Input,s.Closed,s.Part,s.Edges,s.Speed);
    }).ToArray();
    RigidTransform DynamicPartWorld(DynamicPart p,IReadOnlyDictionary<Guid,RigidTransform> world)
    {
        if(held.TryGetValue(p.Id,out var grip)&&world.TryGetValue(grip.Gripper,out var gWorld))return gWorld.Then(grip.Relative);
        return p.World;
    }
    RuntimePartState[] DynamicPartsSnapshot(IReadOnlyDictionary<Guid,RigidTransform> world)=>
        dynamicParts.Values.OrderBy(p=>p.Serial).Select(p=>new RuntimePartState(p.Id,p.Serial,p.TypeId,p.Parameters,DynamicPartWorld(p,world).Frame(),p.State,p.SlotIndex)).ToArray();
    Pose ComputeStationSlotPose(CellSequence f,Guid basePointId,int slotIndex,double zOffset=0)
    {
        var st=f.Station!;var cols=st.Cols;var row=slotIndex/cols;var col=slotIndex%cols;
        var refPoint=project.TeachPoints!.Single(p=>p.Id==basePointId);
        var robotDev=Find(f.RobotId);
        var baseTcp=RobotModels.Forward(robotDev.Robot!,refPoint.Joints).Tcp.Pose;
        var dx=(row-(st.Rows-1)/2.0)*st.PitchX;
        var dy=(col-(st.Cols-1)/2.0)*st.PitchY;
        return new(baseTcp.X+dx,baseTcp.Y+dy,baseTcp.Z+zOffset,baseTcp.Rx,baseTcp.Ry,baseTcp.Rz);
    }
    void EnsureStationCanReconfigure(ProjectDocument candidate)
    {
        if(stationSlots.Count==0||project.CellSequence is not {Station:not null} current)return;
        var next=candidate.CellSequence;
        static Guid?[] StationPoints(CellSequence f)=>f.Steps.Where(s=>s.Action=="MoveStation").Select(s=>s.PointId).Distinct().Order().ToArray();
        var points=StationPoints(current);
        bool PointUnchanged(Guid? id)=>
            project.TeachPoints?.FirstOrDefault(p=>p.Id==id) is { } oldPoint&&
            candidate.TeachPoints?.FirstOrDefault(p=>p.Id==id) is { } newPoint&&
            oldPoint.Joints.SequenceEqual(newPoint.Joints);
        var oldRobot=project.Devices.FirstOrDefault(d=>d.Id==current.RobotId);
        var newRobot=candidate.Devices.FirstOrDefault(d=>d.Id==current.RobotId);
        if(next is null||current.Station!=next.Station||current.RobotId!=next.RobotId||
           !points.SequenceEqual(StationPoints(next))||!points.All(PointUnchanged)||
           oldRobot?.Transform!=newRobot?.Transform||oldRobot?.ParentId!=newRobot?.ParentId||
           oldRobot?.AttachmentFrameId!=newRobot?.AttachmentFrameId||oldRobot?.Robot?.Geometry!=newRobot?.Robot?.Geometry)
            throw new DomainException("StationOccupied","Clear the occupied pallet before changing its configuration.",409);
    }
    StationRuntimeState? StationSnapshot()
    {
        if(project.CellSequence is not CellSequence f||f.Station is not PalletStation st)return null;
        var basePointId=f.Steps.FirstOrDefault(s=>s.Action=="MoveStation")?.PointId;
        var total=st.Rows*st.Cols;var slots=new StationSlotState[total];
        for(int i=0;i<total;i++){
            Guid? pid=stationSlots.TryGetValue(i,out var g)?g:null;
            int? serial=pid.HasValue&&dynamicParts.TryGetValue(pid.Value,out var dp)?dp.Serial:(pid.HasValue?project.Devices.FirstOrDefault(d=>d.Id==pid.Value)?.DeviceNumber:null);
            var pose=basePointId.HasValue?ComputeStationSlotPose(f,basePointId.Value,i):new Pose();
            slots[i]=new(i,i/st.Cols,i%st.Cols,pid,serial,pose);
        }
        return new(st.Rows,st.Cols,stationSlots.Count,total,activeStationSlot,slots);
    }
    CellRunState CellSnapshot(IReadOnlyDictionary<Guid,RigidTransform>? world=null)
    {
        var onBelt=dynamicParts.Values.Count(p=>p.State=="OnBelt");
        if(world is not null&&project.CellSequence is CellSequence cf&&world.TryGetValue(cf.ConveyorId,out var bw)){
            var belt=project.Devices.FirstOrDefault(d=>d.Id==cf.ConveyorId);
            if(belt is not null){
                foreach(var d in project.Devices.Where(p=>Pickable(p)&&p.Visible&&!held.ContainsKey(p.Id)&&!ejectedStaticParts.Contains(p.Id))){
                    var loc=bw.Inverse().Then(world[d.Id]).Frame().Pose;
                    if(Math.Abs(loc.Y)<=(belt.Parameters.SizeY-d.Parameters.SizeY)/2&&Math.Abs(loc.Z-(belt.Parameters.SizeZ/2+d.Parameters.SizeZ/2))<=3&&Math.Abs(loc.X)<=(belt.Parameters.SizeX-d.Parameters.SizeX)/2+1)onBelt++;
                }
            }
        }
        var ppm=flowElapsed>1&&cycleCount>0?cycleCount/(flowElapsed/60.0):0;
        return new(flowStatus,flowStatus is "Running" or "Paused"?flowIndex+1:flowIndex,project.CellSequence?.Steps.Length??0,flowMessage,flowError,flowElapsed,held.Keys.Select(id=>(Guid?)id).FirstOrDefault(),VisionSnapshot(),cycleCount,project.CellSequence?.MaxCycles??1,okCount,ngCount,stepMode,pauseRequested,StationSnapshot(),spawnedCount,onBelt,ppm);
    }
    void CheckInstrumentOwner(Guid? owner)
    {
        if(flowStatus is "Running" or "Paused"&&owner!=flowOwner)throw new DomainException("CellActive","工作单元持有设备控制权，请先停止流程。",409);
    }
    public RuntimeSnapshot SetConveyor(Guid id,double speed,Guid? owner=null)
    {
        lock(gate){
            CheckInstrumentOwner(owner);if(Find(id).Conveyor is null)throw new DomainException("InvalidInstrument","此设备不是传送带。");
            if(!double.IsFinite(speed)||speed is <0 or >1000)throw new DomainException("InvalidInstrument","速度须为 0—1000 mm/s，0 表示停止。");
            var state=InstrumentAt(id);
            if(speed>0&&state.Owner.HasValue&&state.Owner!=owner)throw new DomainException("ControlBusy","传送带由其他控制者持有，请先停止。",409);
            state.Speed=speed;state.Owner=speed==0?null:owner;state.Heartbeat=controlClock.GetTimestamp();return BuildRuntime();
        }
    }
    public RuntimeSnapshot SetGripper(Guid id,bool close,Guid? owner=null)
    {
        lock(gate){
            CheckInstrumentOwner(owner);var d=Find(id);if(d.Gripper is null)throw new DomainException("InvalidInstrument","此设备不是夹爪。");
            var s=InstrumentAt(id);var runtime=BuildRuntime();
            if(!close){
                if(s.Part is Guid part){
                    var partPose=held.TryGetValue(part,out var gInfo)?new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==gInfo.Gripper).World.Matrix).Then(gInfo.Relative):
                        dynamicParts.TryGetValue(part,out var dp0)?dp0.World:new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==part).World.Matrix);
                    if(dynamicParts.TryGetValue(part,out var dp)){
                        dp.World=partPose;dp.State=activeStationSlot.HasValue?"Placed":"Released";
                        if(activeStationSlot is int slot){stationSlots[slot]=part;dp.SlotIndex=slot;activeStationSlot=null;}
                    }else{
                        partWorld[part]=partPose;
                        if(activeStationSlot is int slot){stationSlots[slot]=part;activeStationSlot=null;}
                    }
                    held.Remove(part);
                }
                s.Part=null;s.Closed=false;return BuildRuntime();
            }
            if(d.ParentId is null||Find(d.ParentId.Value).Robot is null||d.AttachmentFrameId!="tool")throw new DomainException("InvalidInstrument","先将夹爪挂载到机器人的 TCP。");
            s.Closed=true;if(s.Part.HasValue)return BuildRuntime();
            var world=new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==id).World.Matrix);
            var excluded=new HashSet<Guid>{id};for(var p=d.ParentId;p.HasValue;p=Find(p.Value).ParentId)excluded.Add(p.Value);
            var staticCandidates=project.Devices.Where(p=>Pickable(p)&&p.Visible&&!held.ContainsKey(p.Id)&&!excluded.Contains(p.Id)&&!ejectedStaticParts.Contains(p.Id))
                .Select(p=>(Id:p.Id,World:new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==p.Id).World.Matrix),Order:p.DeviceNumber));
            var dynCandidates=dynamicParts.Values.Where(p=>!held.ContainsKey(p.Id)&&p.State!="Placed")
                .Select(p=>(Id:p.Id,World:p.World,Order:100000+p.Serial));
            var candidate=staticCandidates.Concat(dynCandidates)
                .Select(p=>new{p.Id,p.World,p.Order,distance=(V3.Position(p.World)-V3.Position(world)).Length})
                .Where(p=>p.distance<=d.Gripper.GraspRange).OrderBy(p=>p.distance).ThenBy(p=>p.Order).FirstOrDefault();
            if(candidate is not null){
                held[candidate.Id]=(id,world.Inverse().Then(candidate.World));
                if(dynamicParts.TryGetValue(candidate.Id,out var dp))dp.State="Held";else partWorld.Remove(candidate.Id);
                s.Part=candidate.Id;
            }
            return BuildRuntime();
        }
    }
    public RuntimeSnapshot ClearStation()
    {
        lock(gate){
            EnsureIdle();
            foreach(var pid in stationSlots.Values.ToArray()){
                if(!dynamicParts.Remove(pid))partWorld.Remove(pid);
            }
            foreach(var dp in dynamicParts.Values.Where(p=>p.State=="Placed").ToArray())dynamicParts.Remove(dp.Id);
            stationSlots.Clear();activeStationSlot=null;
            return BuildRuntime();
        }
    }
    public RuntimeSnapshot SpawnPartOnConveyor(Guid conveyorId,Guid? owner=null)=>SpawnPartCore(conveyorId,owner,allowExistingEntry:false);
    RuntimeSnapshot SpawnPartCore(Guid conveyorId,Guid? owner,bool allowExistingEntry)
    {
        lock(gate){
            CheckInstrumentOwner(owner);
            var belt=Find(conveyorId);if(belt.Conveyor is null)throw new DomainException("InvalidInstrument","此设备不是传送带。");
            var template=project.Devices.FirstOrDefault(Pickable);
            var typeId=template?.TypeId??"material.workpiece";
            var param=template?.Parameters??new DeviceParameters(SizeX:40,SizeY:40,SizeZ:40);
            var feeder=project.CellSequence?.Feeder??new FeederSettings();
            var runtime=BuildRuntime();
            var beltWorld=new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==conveyorId).World.Matrix);
            var beltInv=beltWorld.Inverse();
            var entryX=-(belt.Parameters.SizeX-param.SizeX)/2+Math.Min(12,Math.Max(0,(belt.Parameters.SizeX-param.SizeX)/4));
            var minClearance=param.SizeX+feeder.MinGap;
            bool IsBlocking(RigidTransform w,DeviceParameters pp){
                var loc=beltInv.Then(w).Frame().Pose;
                return Math.Abs(loc.Z-(belt.Parameters.SizeZ/2+pp.SizeZ/2))<=5&&Math.Abs(loc.X-entryX)<(param.SizeX+pp.SizeX)/2+feeder.MinGap;
            }
            var staticBlocking=project.Devices.Any(p=>Pickable(p)&&p.Visible&&!held.ContainsKey(p.Id)&&!ejectedStaticParts.Contains(p.Id)&&IsBlocking(new(runtime.Devices.Single(x=>x.DeviceId==p.Id).World.Matrix),p.Parameters));
            var dynBlocking=dynamicParts.Values.Any(p=>!held.ContainsKey(p.Id)&&IsBlocking(p.World,p.Parameters));
            if(staticBlocking||dynBlocking){
                if(allowExistingEntry&&staticBlocking&&!dynBlocking&&cycleCount==0&&spawnedCount==0)return runtime;
                throw new DomainException("FeederBlocked","传送带入口仍有未移走的工件，暂无法供料。",409);
            }
            if(dynamicParts.Count>=48){
                var oldest=dynamicParts.Values.Where(p=>!held.ContainsKey(p.Id)&&p.State!="OnBelt"&&!stationSlots.Values.Contains(p.Id)).OrderBy(p=>p.Serial).FirstOrDefault();
                if(oldest is not null)dynamicParts.Remove(oldest.Id);
            }
            var maxY=Math.Max(0,(belt.Parameters.SizeY-param.SizeY)/2-2);
            var randY=feeder.RandomY>0?Math.Clamp((feederRandom.NextDouble()*2-1)*feeder.RandomY,-maxY,maxY):0;
            var randRz=feeder.RandomRz>0?(feederRandom.NextDouble()*2-1)*feeder.RandomRz:0;
            var localPose=new Pose(entryX,randY,belt.Parameters.SizeZ/2+param.SizeZ/2,0,0,randRz);
            var dp=new DynamicPart(Guid.NewGuid(),++nextPartSerial,typeId,param,beltWorld.Then(RigidTransform.FromPose(localPose)));
            dynamicParts[dp.Id]=dp;spawnedCount++;
            return BuildRuntime();
        }
    }
    public RuntimeSnapshot ResetCell()
    {
        lock(gate){EnsureIdle();instruments.Clear();partWorld.Clear();held.Clear();dynamicParts.Clear();stationSlots.Clear();rejectedParts.Clear();ejectedStaticParts.Clear();triggerEvents.Clear();spawnedCount=0;nextPartSerial=0;flowStatus="Idle";flowIndex=0;flowElapsed=0;flowError=null;ResetFlowCounters();ResetVision();flowMessage="物料与工位已复位；机器人姿态保持。";return BuildRuntime();}
    }
    public WorkspaceSnapshot ClearCellFault()
    {
        lock(gate){
            if(flowStatus is "Running" or "Paused")throw new DomainException("CellActive","工作单元正在运行或已暂停，请先停止。",409);
            flowStatus="Idle";flowIndex=0;flowElapsed=0;stepElapsed=0;stepStarted=false;flowCommand=null;flowError=null;
            ResetFlowCounters();ResetVision();flowMessage="故障已复位，工作单元待机。";
            return Snapshot();
        }
    }
    public void StopCell(string message="工作单元已停止")
    {
        lock(gate){
            foreach(var s in instruments.Values){s.Speed=0;s.Owner=null;}
            pausedBelts.Clear();stepMode=false;pauseRequested=false;
            if(visionStatus=="Waiting"){visionStatus="Idle";visionMessage="工作单元已停止，等待中的视觉请求已取消";}
            if(flowStatus is "Running" or "Paused"){flowStatus="Cancelled";flowMessage=message;var robot=project.CellSequence?.RobotId;if(robot.HasValue&&motions.TryGetValue(robot.Value,out var m)){if(m.Status=="Running"){m.Status="Cancelled";revision++;dirty=true;}controls.Remove(robot.Value);}}
        }
    }
    void FreezeBeltsForPause()
    {
        pausedBelts.Clear();
        foreach(var (id,s) in instruments){if(s.Speed>0&&s.Owner==flowOwner){pausedBelts[id]=s.Speed;s.Speed=0;}}
    }
    void RestoreBeltsFromPause()
    {
        foreach(var (id,spd) in pausedBelts){if(instruments.TryGetValue(id,out var s)){s.Speed=spd;s.Owner=flowOwner;s.Heartbeat=controlClock.GetTimestamp();}}
        pausedBelts.Clear();
    }
    public WorkspaceSnapshot PauseCell()
    {
        lock(gate){
            if(flowStatus!="Running"||project.CellSequence is not CellSequence f)throw new DomainException("CellNotRunning","工作单元未在运行，无法暂停。",409);
            var step=f.Steps[flowIndex];
            if(stepStarted&&(step.Action is "MoveTeach" or "MoveVision" or "MoveStation")){
                pauseRequested=true;flowMessage="等待当前运动完成后暂停："+step.Name;return Snapshot();
            }
            FreezeBeltsForPause();flowStatus="Paused";stepMode=false;pauseRequested=false;flowMessage="已暂停："+step.Name;
            return Snapshot();
        }
    }
    public WorkspaceSnapshot ResumeCell()
    {
        lock(gate){
            if(flowStatus!="Paused"||project.CellSequence is not CellSequence f)throw new DomainException("CellNotPaused","工作单元未处于暂停状态。",409);
            RestoreBeltsFromPause();flowStatus="Running";stepMode=false;pauseRequested=false;flowMessage="继续执行："+f.Steps[flowIndex].Name;
            return Snapshot();
        }
    }
    public WorkspaceSnapshot StepCell()
    {
        lock(gate){
            if(flowStatus=="Failed")throw new DomainException("CellFaulted","工作单元处于故障状态，请先执行故障复位。",409);
            if(flowStatus=="Running")throw new DomainException("CellActive","工作单元正在运行，请先暂停再单步执行。",409);
            if(flowStatus=="Paused"&&project.CellSequence is CellSequence f){
                RestoreBeltsFromPause();flowStatus="Running";stepMode=true;pauseRequested=false;flowMessage="单步执行："+f.Steps[flowIndex].Name;
                return Snapshot();
            }
            StartCellCore(singleStep:true);
            return Snapshot();
        }
    }
    public CameraTriggerEvent[] TriggerEvents(Guid camera,long after=0)
    {
        lock(gate){if(Find(camera).TypeId!="camera.pinhole")throw new DomainException("NotCamera","此设备不是相机。");return triggerEvents.Where(e=>e.CameraId==camera&&e.Sequence>after&&e.SessionId==sessionId).ToArray();}
    }
    public void UpdateTrigger(long sequence,Guid? capture,Guid? frame,string status,string? error=null)
    {
        lock(gate){var i=triggerEvents.FindIndex(e=>e.Sequence==sequence);if(i>=0)triggerEvents[i]=triggerEvents[i] with{CaptureId=capture,FrameId=frame,Status=status,Error=error};}
    }
    public CameraTriggerEvent[] PendingTriggers(){lock(gate)return triggerEvents.Where(e=>e.Status=="Pending"&&e.SessionId==sessionId).ToArray();}
    public void AdvanceIndustrial(double seconds)
    {
        if(!double.IsFinite(seconds)||seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
        lock(gate){
            while(seconds>1e-9){
                var dt=Math.Min(.01,seconds);seconds-=dt;var runtime=BuildRuntime();
                foreach(var belt in project.Devices.Where(d=>d.Conveyor is not null&&InstrumentAt(d.Id).Speed>0)){
                    var basis=new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==belt.Id).World.Matrix);
                    var invBasis=basis.Inverse();
                    var speed=InstrumentAt(belt.Id).Speed;
                    var minGap=project.CellSequence?.Feeder?.MinGap??20;
                    var onBelt=new List<(bool IsDynamic,Guid Id,DeviceParameters Params,Pose Local)>();
                    foreach(var part in project.Devices.Where(Pickable).Where(d=>!held.ContainsKey(d.Id)&&d.Visible&&!ejectedStaticParts.Contains(d.Id))){
                        var w=new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==part.Id).World.Matrix);var loc=invBasis.Then(w).Frame().Pose;
                        if(Math.Abs(loc.Y)>(belt.Parameters.SizeY-part.Parameters.SizeY)/2||Math.Abs(loc.Z-(belt.Parameters.SizeZ/2+part.Parameters.SizeZ/2))>3||Math.Abs(loc.X)>(belt.Parameters.SizeX-part.Parameters.SizeX)/2+1)continue;
                        onBelt.Add((false,part.Id,part.Parameters,loc));
                    }
                    foreach(var dp in dynamicParts.Values.Where(p=>!held.ContainsKey(p.Id)&&p.State=="OnBelt")){
                        var loc=invBasis.Then(dp.World).Frame().Pose;
                        if(Math.Abs(loc.Y)>(belt.Parameters.SizeY-dp.Parameters.SizeY)/2||Math.Abs(loc.Z-(belt.Parameters.SizeZ/2+dp.Parameters.SizeZ/2))>3||Math.Abs(loc.X)>(belt.Parameters.SizeX-dp.Parameters.SizeX)/2+1)continue;
                        onBelt.Add((true,dp.Id,dp.Parameters,loc));
                    }
                    onBelt.Sort((a,b)=>b.Local.X.CompareTo(a.Local.X));
                    double? frontX=null;double frontHalf=0;
                    foreach(var item in onBelt){
                        var beltEnd=(belt.Parameters.SizeX-item.Params.SizeX)/2;
                        var limit=frontX.HasValue?Math.Min(beltEnd,frontX.Value-frontHalf-item.Params.SizeX/2-minGap):beltEnd;
                        var nextX=item.Local.X>=limit?item.Local.X:Math.Min(limit,item.Local.X+speed*dt);
                        if(nextX>=beltEnd-1e-6&&rejectedParts.TryGetValue(item.Id,out var rejectBelt)&&rejectBelt==belt.Id){
                            rejectedParts.Remove(item.Id);
                            if(item.IsDynamic)dynamicParts.Remove(item.Id);
                            else {
                                // The initial editable scene object stays in the project and returns on ResetCell.
                                ejectedStaticParts.Add(item.Id);
                                partWorld[item.Id]=basis.Then(RigidTransform.FromPose(item.Local with{
                                    X=(belt.Parameters.SizeX+item.Params.SizeX)/2+minGap,
                                    Z=-belt.Parameters.SizeZ/2-item.Params.SizeZ/2
                                }));
                            }
                            continue;
                        }
                        var updated=basis.Then(RigidTransform.FromPose(item.Local with{X=nextX}));
                        if(item.IsDynamic)dynamicParts[item.Id].World=updated;else partWorld[item.Id]=updated;
                        frontX=nextX;frontHalf=item.Params.SizeX/2;
                    }
                }
                runtime=BuildRuntime();
                foreach(var sensor in project.Devices.Where(d=>d.Photoelectric is not null)){
                    var s=InstrumentAt(sensor.Id);var inv=new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==sensor.Id).World.Matrix).Inverse();
                    var box=sensor.Parameters;
                    bool Overlaps(RigidTransform w,DeviceParameters p){
                        var loc=V3.Transform(inv,V3.Position(w));
                        return Math.Abs(loc.X)<=(box.SizeX+p.SizeX)/2&&Math.Abs(loc.Y)<=(box.SizeY+p.SizeY)/2&&Math.Abs(loc.Z)<=(box.SizeZ+p.SizeZ)/2;
                    }
                    Guid? foundId=project.Devices.Where(Pickable).Where(d=>d.Visible&&!ejectedStaticParts.Contains(d.Id)).FirstOrDefault(part=>Overlaps(new(runtime.Devices.Single(x=>x.DeviceId==part.Id).World.Matrix),part.Parameters))?.Id;
                    if(!foundId.HasValue){
                        var dynFound=dynamicParts.Values.FirstOrDefault(dp=>dp.State!="Placed"&&Overlaps(held.TryGetValue(dp.Id,out var g)?new RigidTransform(runtime.Devices.Single(x=>x.DeviceId==g.Gripper).World.Matrix).Then(g.Relative):dp.World,dp.Parameters));
                        foundId=dynFound?.Id;
                    }
                    var input=sensor.Photoelectric!.Enabled&&foundId.HasValue;
                    if(input&&!s.Input){
                        s.Edges++;if(s.Edges==0)s.Edges++;
                        if(sensor.Photoelectric.StopConveyorId is Guid belt){InstrumentAt(belt).Speed=0;InstrumentAt(belt).Owner=null;}
                        if(sensor.Photoelectric.CameraId is Guid camera){triggerEvents.Add(new(++triggerSequence,sensor.Id,camera,sessionId));while(triggerEvents.Count>128)triggerEvents.RemoveAt(0);}
                    }
                    s.Input=input;s.Part=foundId;
                }
                AdvanceCell(dt);
            }
        }
    }
    public WorkspaceSnapshot GeneratePickPlace(Guid robot,Guid conveyor,Guid sensor,Guid gripper,Guid camera,Guid[] points,double speed,long expected)
    {
        lock(gate){
            Check(expected);EnsureIdle();if(points is null||points.Length!=6)throw new DomainException("InvalidCellSequence","请选择六个示教点：取料接近、取料、抬升、放料接近、放料、退回。");
            var steps=new List<CellStep>{
                new("打开夹爪","Grip",gripper,Value:0),new("启动传送带","Conveyor",conveyor,Value:Find(conveyor).Conveyor?.Speed??80),
                new("等待光电上升沿","WaitSensor",sensor,Timeout:60),new("停带确认","Conveyor",conveyor,Value:0),
                new("等待光电触发图像完成","WaitCapture",camera,Timeout:15)};
            string[] names=["取料接近","到达取料点","抬升工件","放料接近","到达放料点","退回安全位"];
            for(int i=0;i<6;i++){steps.Add(new(names[i],"MoveTeach",robot,points[i]));if(i==1)steps.Add(new("闭合夹爪并确认工件","Grip",gripper,Value:1));if(i==4)steps.Add(new("打开夹爪并放置","Grip",gripper,Value:0));}
            var f=new CellSequence(Guid.NewGuid(),"光电停带 · 示教取放",robot,conveyor,sensor,gripper,camera,steps.ToArray(),speed);
            var devices=project.Devices.Select(d=>d.Id==sensor?d with{Photoelectric=new(camera,conveyor)}:d).ToArray();
            return Commit(project with{Devices=devices,CellSequence=f});
        }
    }
    public WorkspaceSnapshot GenerateVisionPickPlace(Guid robot,Guid conveyor,Guid sensor,Guid gripper,Guid camera,Guid[] points,double speed,long expected)
    {
        lock(gate){
            Check(expected);EnsureIdle();if(points is null||points.Length!=6)throw new DomainException("InvalidCellSequence","请选择六个示教点：取料接近、基准取料、抬升、放料接近、放料、退回。");
            var steps=new List<CellStep>{
                new("打开夹爪","Grip",gripper,Value:0),
                new("启动传送带","Conveyor",conveyor,Value:Find(conveyor).Conveyor?.Speed??80),
                new("等待光电上升沿","WaitSensor",sensor,Timeout:60),
                new("停带确认","Conveyor",conveyor,Value:0),
                new("等待光电触发图像完成","WaitCapture",camera,Timeout:15),
                new("等待视觉定位结果","WaitVision",camera,Timeout:15),
                new("视觉取料接近","MoveVision",robot,points[1],Value:80),
                new("视觉到达取料点","MoveVision",robot,points[1],Value:0),
                new("闭合夹爪并确认工件","Grip",gripper,Value:1),
                new("视觉抬升工件","MoveVision",robot,points[1],Value:100),
                new("放料接近","MoveTeach",robot,points[3]),
                new("到达放料点","MoveTeach",robot,points[4]),
                new("打开夹爪并放置","Grip",gripper,Value:0),
                new("退回安全位","MoveTeach",robot,points[5])};
            var f=new CellSequence(Guid.NewGuid(),"光电停带 · 视觉引导取放",robot,conveyor,sensor,gripper,camera,steps.ToArray(),speed);
            var devices=project.Devices.Select(d=>d.Id==sensor?d with{Photoelectric=new(camera,conveyor)}:d).ToArray();
            return Commit(project with{Devices=devices,CellSequence=f});
        }
    }
    public WorkspaceSnapshot GenerateVisionBranchPickPlace(Guid robot,Guid conveyor,Guid sensor,Guid gripper,Guid camera,Guid[] points,double speed,long expected,int maxCycles=1)
    {
        lock(gate){
            Check(expected);EnsureIdle();if(points is null||points.Length!=6)throw new DomainException("InvalidCellSequence","请选择六个示教点：取料接近、基准取料、抬升、放料接近、放料、退回。");
            var beltSpeed=Find(conveyor).Conveyor?.Speed??80;
            var steps=new List<CellStep>{
                new("打开夹爪","Grip",gripper,Value:0,Label:"START"),
                new("启动传送带","Conveyor",conveyor,Value:beltSpeed),
                new("等待光电上升沿","WaitSensor",sensor,Timeout:60),
                new("停带确认","Conveyor",conveyor,Value:0),
                new("等待光电触发图像完成","WaitCapture",camera,Timeout:15),
                new("等待视觉结果（NG→放行）","WaitVision",camera,Timeout:15,TargetLabel:"NG_PASS"),
                new("视觉取料接近","MoveVision",robot,points[1],Value:80),
                new("视觉到达取料点","MoveVision",robot,points[1],Value:0),
                new("闭合夹爪并确认工件","Grip",gripper,Value:1),
                new("视觉抬升工件","MoveVision",robot,points[1],Value:100),
                new("放料接近","MoveTeach",robot,points[3]),
                new("到达放料点","MoveTeach",robot,points[4]),
                new("打开夹爪并放置","Grip",gripper,Value:0),
                new("退回安全位","MoveTeach",robot,points[5]),
                new("跳过排废分支","Jump",TargetLabel:"END"),
                new("NG 传送带放行排废","Conveyor",conveyor,Value:beltSpeed,Label:"NG_PASS"),
                new("等待 NG 件离开光电","WaitIo",sensor,Value:0,Timeout:15),
                new("排废稳定延时","Delay",Value:0.8,Timeout:10),
                new("本轮结束停带","Conveyor",conveyor,Value:0,Label:"END")};
            var f=new CellSequence(Guid.NewGuid(),"视觉分支 · OK抓取 / NG排废",robot,conveyor,sensor,gripper,camera,steps.ToArray(),speed,maxCycles);
            var devices=project.Devices.Select(d=>d.Id==sensor?d with{Photoelectric=new(camera,conveyor)}:d).ToArray();
            return Commit(project with{Devices=devices,CellSequence=f});
        }
    }
    public WorkspaceSnapshot GeneratePalletizing(Guid robot,Guid conveyor,Guid sensor,Guid gripper,Guid camera,Guid[] points,double speed,long expected,bool visionGuided=false,int rows=2,int cols=2,double pitchX=56,double pitchY=56,double randomY=0,double randomRz=0)
    {
        lock(gate){
            Check(expected);EnsureIdle();if(points is null||points.Length!=6)throw new DomainException("InvalidCellSequence","请选择六个示教点：取料接近、取料/基准、抬升、放料接近、放料/工位基准、退回。");
            var beltSpeed=Find(conveyor).Conveyor?.Speed??80;
            var total=rows*cols;
            var steps=new List<CellStep>{
                new("打开夹爪","Grip",gripper,Value:0,Label:"START"),
                new("入口自动供料","SpawnPart",conveyor,Timeout:15),
                new("启动传送带","Conveyor",conveyor,Value:beltSpeed),
                new("等待光电上升沿","WaitSensor",sensor,Timeout:60),
                new("停带确认","Conveyor",conveyor,Value:0),
                new("等待光电触发图像完成","WaitCapture",camera,Timeout:15)
            };
            if(visionGuided){
                steps.Add(new("等待视觉结果（NG→放行）","WaitVision",camera,Timeout:15,TargetLabel:"NG_PASS"));
                steps.Add(new("视觉取料接近","MoveVision",robot,points[1],Value:80));
                steps.Add(new("视觉到达取料点","MoveVision",robot,points[1],Value:0));
                steps.Add(new("闭合夹爪并确认工件","Grip",gripper,Value:1));
                steps.Add(new("视觉抬升工件","MoveVision",robot,points[1],Value:100));
            }else{
                steps.Add(new("取料接近","MoveTeach",robot,points[0]));
                steps.Add(new("到达取料点","MoveTeach",robot,points[1]));
                steps.Add(new("闭合夹爪并确认工件","Grip",gripper,Value:1));
                steps.Add(new("抬升工件","MoveTeach",robot,points[2]));
            }
            steps.Add(new("工位码放接近","MoveStation",robot,points[4],Value:100));
            steps.Add(new("工位精准下放","MoveStation",robot,points[4],Value:0));
            steps.Add(new("释放工件并标记占用","Grip",gripper,Value:0));
            steps.Add(new("工位安全抬升","MoveStation",robot,points[4],Value:100));
            steps.Add(new("退回安全位","MoveTeach",robot,points[5]));
            if(visionGuided){
                steps.Add(new("跳过排废分支","Jump",TargetLabel:"END"));
                steps.Add(new("NG 传送带放行排废","Conveyor",conveyor,Value:beltSpeed,Label:"NG_PASS"));
                steps.Add(new("等待 NG 件离开光电","WaitIo",sensor,Value:0,Timeout:15));
                steps.Add(new("排废稳定延时","Delay",Value:0.8,Timeout:10));
                steps.Add(new("本轮结束停带","Conveyor",conveyor,Value:0,Label:"END"));
            }
            var title=visionGuided?$"视觉分拣码垛 · {rows}×{cols} 料盘":$"连续自动码垛 · {rows}×{cols} 料盘";
            var f=new CellSequence(Guid.NewGuid(),title,robot,conveyor,sensor,gripper,camera,steps.ToArray(),speed,visionGuided?0:total,new FeederSettings(randomY,randomRz,20),new PalletStation(rows,cols,pitchX,pitchY));
            var devices=project.Devices.Select(d=>d.Id==sensor?d with{Photoelectric=new(camera,conveyor)}:d).ToArray();
            return Commit(project with{Devices=devices,CellSequence=f});
        }
    }
    public VisionHandshakeState SubmitVisionResult(uint requestId,bool ok,double x,double y,double rz,long triggerSequence=0,string frame="base",Guid? expectedSession=null)
    {
        lock(gate){
            if(expectedSession.HasValue&&expectedSession.Value!=sessionId)throw new DomainException("SessionChanged","工程会话已变化，请重新读取状态。",409);
            if(frame is not ("base" or "world" or "work"))throw new DomainException("InvalidFrame","视觉坐标系仅支持 base、world 或 work。");
            if(requestId==0)throw new DomainException("VisionStaleRequest","视觉请求号不能为零。");
            if(requestId==visionRequestId&&visionConsumed)throw new DomainException("VisionDuplicateResult","该视觉请求号已消费，拒绝重复提交。",409);
            if(flowStatus!="Running"||visionStatus!="Waiting")throw new DomainException("VisionNotWaiting","当前工作单元未处于等待视觉结果状态。",409);
            if(requestId!=visionRequestId)throw new DomainException("VisionStaleRequest",$"视觉请求号不匹配（当前等待 #{visionRequestId}，收到 #{requestId}）。",409);
            if(triggerSequence!=0&&triggerSequence!=visionTriggerSequence)throw new DomainException("VisionFrameMismatch",$"曝光触发序号不匹配（当前 #{visionTriggerSequence}，收到 #{triggerSequence}）。",409);
            if(!ok){
                visionConsumed=true;visionStatus="ReceivedNg";visionError="VisionNg";visionMessage=$"视觉请求 #{requestId} 判定 NG";
                visionResult=new(requestId,visionTriggerSequence,false,0,0,0,frame);
                return VisionSnapshot();
            }
            if(!double.IsFinite(x)||!double.IsFinite(y)||!double.IsFinite(rz)||Math.Abs(x)>2000||Math.Abs(y)>2000||Math.Abs(rz)>360)
                throw new DomainException("InvalidVisionResult","视觉目标 X/Y/Rz 超出安全范围或非有效数值。");
            visionConsumed=true;visionStatus="ReceivedOk";visionError=null;visionMessage=$"已接收视觉目标 ({x:F1}, {y:F1}, {rz:F1}°)";
            visionResult=new(requestId,visionTriggerSequence,true,x,y,rz,frame);
            return VisionSnapshot();
        }
    }
    public WorkspaceSnapshot StartCell()
    {
        lock(gate){StartCellCore(singleStep:false);return Snapshot();}
    }
    void StartCellCore(bool singleStep)
    {
        if(flowStatus=="Failed")throw new DomainException("CellFaulted","工作单元处于故障状态，请先执行故障复位。",409);
        EnsureIdle();var f=project.CellSequence??throw new DomainException("InvalidCellSequence","请先生成示教取放流程。");ValidateIndustrial(project);
        var binding=Find(f.SensorId).Photoelectric!;
        if(binding.CameraId!=f.CameraId||binding.StopConveyorId!=f.ConveyorId)throw new DomainException("InvalidCellSequence","光电停带/相机绑定与流程不一致，请重新生成流程。");
        if(InstrumentAt(f.GripperId).Part.HasValue)throw new DomainException("InvalidCellSequence","夹爪仍持有工件，请先手动恢复或复位物料，再重新运行。");
        if(InstrumentAt(f.SensorId).Input)throw new DomainException("InvalidCellSequence","光电当前已遮挡；请先复位物料或移出检测区。");
        var signature=Signature(f.RobotId);var start=motions[f.RobotId].Joints;
        foreach(var step in f.Steps.Where(s=>s.Action is "MoveTeach" or "MoveVision" or "MoveStation")){
            var p=project.TeachPoints!.Single(p=>p.Id==step.PointId);if(p.DependencySignature!=signature)throw new DomainException("StaleTeachPoint","流程包含失效示教点，请重新校验。");
            if(step.Action=="MoveTeach"){PlanJoints(f.RobotId,start,p.Joints,f.SpeedPercent,p.Id);start=p.Joints;}
        }
        ClaimRobot(f.RobotId,flowOwner);ResetFlowCounters();ResetVision();stepMode=singleStep;flowStatus="Running";flowIndex=0;flowElapsed=0;stepElapsed=0;stepStarted=false;flowCommand=null;flowError=null;flowSensorBaseline=InstrumentAt(f.SensorId).Edges;flowTrigger=triggerSequence;flowMessage=(singleStep?"单步执行：":"准备执行：")+f.Steps[0].Name;
    }
    public WorkspaceSnapshot SetCellSequence(CellSequence sequence,long expected)
    {lock(gate){Check(expected);return Commit(project with{CellSequence=sequence});}}
    static int FindLabelIndex(CellSequence f,string target)
    {
        var key=target.Trim();
        for(int i=0;i<f.Steps.Length;i++)if(string.Equals(f.Steps[i].Label?.Trim(),key,StringComparison.Ordinal))return i;
        throw new DomainException("InvalidCellSequence","跳转目标标签不存在："+target);
    }
    void AdvanceCell(double seconds)
    {
        if(flowStatus=="Paused"&&project.CellSequence is CellSequence pf){
            if(controls.TryGetValue(pf.RobotId,out var pc)&&pc.Owner==flowOwner)HeartbeatOwner(flowOwner,++flowHeartbeat);
            return;
        }
        if(flowStatus!="Running"||project.CellSequence is not CellSequence f)return;
        flowElapsed+=seconds;stepElapsed+=seconds;
        try{
            if(!controls.TryGetValue(f.RobotId,out var control)||control.Owner!=flowOwner)throw new DomainException(motions[f.RobotId].ErrorCode??"NoControl",motions[f.RobotId].Message??"流程机器人控制权已撤销。");
            HeartbeatOwner(flowOwner,++flowHeartbeat);
            var jumps=0;
            while(flowStatus=="Running"){
                var step=f.Steps[flowIndex];if(!pauseRequested)flowMessage=step.Name;
                if(stepElapsed>step.Timeout){
                    if(step.Action=="WaitVision"){visionStatus="Timeout";visionError="VisionTimeout";visionMessage="等待视觉结果超时";throw new DomainException("VisionTimeout","等待视觉结果超时："+step.Name);}
                    throw new DomainException("CellTimeout","步骤超时："+step.Name);
                }
                bool done=false;int? nextIndex=null;
                switch(step.Action){
                    case "Conveyor":SetConveyor(step.DeviceId!.Value,step.Value,flowOwner);done=true;break;
                    case "SpawnPart":
                        try{SpawnPartCore(step.DeviceId!.Value,flowOwner,allowExistingEntry:true);done=true;}
                        catch(DomainException se)when(se.Code=="FeederBlocked"){if(stepElapsed>step.Timeout)throw;}
                        break;
                    case "Grip":SetGripper(step.DeviceId!.Value,step.Value==1,flowOwner);if(step.Value==1&&!InstrumentAt(step.DeviceId.Value).Part.HasValue)throw new DomainException("GripEmpty","夹爪闭合但范围内没有工件，请校核取料示教点。");done=true;break;
                    case "WaitSensor":done=InstrumentAt(f.SensorId).Input&&InstrumentAt(f.SensorId).Edges>flowSensorBaseline;break;
                    case "WaitIo":
                        var ioTarget=InstrumentAt(step.DeviceId!.Value);
                        var isHigh=step.DeviceId.Value==f.SensorId?ioTarget.Input:ioTarget.Closed;
                        done=isHigh==(step.Value==1);break;
                    case "WaitCapture":
                        var e=triggerEvents.LastOrDefault(e=>e.Sequence>flowTrigger&&e.SensorId==f.SensorId&&e.CameraId==f.CameraId);
                        if(e?.Status=="Failed")throw new DomainException("RenderFailed",e.Error??"光电触发图像失败。");
                        done=e?.Status=="Completed";break;
                    case "WaitVision":
                        if(!stepStarted){
                            var trig=triggerEvents.LastOrDefault(x=>x.Sequence>flowTrigger&&x.SensorId==f.SensorId&&x.CameraId==f.CameraId&&x.Status=="Completed"&&x.FrameId.HasValue);
                            if(trig is null)throw new DomainException("VisionNoExposure","进入视觉等待前未产生本次循环的有效曝光。");
                            visionRequestId=++visionNextRequest;if(visionRequestId==0)visionRequestId=++visionNextRequest;
                            visionTriggerSequence=trig.Sequence;visionFrameId=trig.FrameId;visionStatus="Waiting";visionConsumed=false;visionError=null;visionResult=null;
                            visionMessage=$"等待视觉结果 #{visionRequestId}（触发 #{visionTriggerSequence}）";stepStarted=true;
                        }
                        if(visionStatus=="ReceivedNg"){
                            ngCount++;
                            if(!string.IsNullOrWhiteSpace(step.TargetLabel)){
                                nextIndex=FindLabelIndex(f,step.TargetLabel!);
                                if(f.Feeder is not null&&f.Station is not null&&InstrumentAt(f.SensorId).Part is Guid rejectedId)
                                    rejectedParts[rejectedId]=f.ConveyorId;
                                done=true;
                            }else throw new DomainException("VisionNg","视觉检测判定 NG，已停止抓取。");
                        }else if(visionStatus=="ReceivedOk"&&visionResult is {Ok:true}){okCount++;done=true;}
                        break;
                    case "Delay":done=stepElapsed>=step.Value;break;
                    case "Jump":nextIndex=FindLabelIndex(f,step.TargetLabel!);done=true;break;
                    case "MoveTeach":
                        if(!stepStarted){var move=PlayTeachPoints(f.RobotId,[step.PointId!.Value],"MoveJ",f.SpeedPercent,revision,flowOwner);flowCommand=move.Runtime.Robots.Single(r=>r.DeviceId==f.RobotId).CommandId;stepStarted=true;}
                        var motion=motions[f.RobotId];
                        if(motion.CommandId!=flowCommand||motion.Status is "Cancelled" or "Failed")throw new DomainException(motion.ErrorCode??"CellCancelled",motion.Message??"示教动作被中断。");
                        done=motion.Status=="Completed";break;
                    case "MoveVision":
                        if(!stepStarted){
                            if(visionResult is not {Ok:true} vr)throw new DomainException("InvalidVisionResult","缺少有效的视觉定位目标。");
                            var refPoint=project.TeachPoints!.Single(p=>p.Id==step.PointId);
                            var robotDev=Find(f.RobotId);
                            var refFrame=RobotModels.Forward(robotDev.Robot!,refPoint.Joints).Tcp;
                            var refMat=refFrame.Matrix;
                            var refRotOnly=new RigidTransform([refMat[0],refMat[1],refMat[2],0,refMat[4],refMat[5],refMat[6],0,refMat[8],refMat[9],refMat[10],0,0,0,0,1]);
                            var rotPose=RigidTransform.FromPose(new Pose(0,0,0,0,0,vr.Rz)).Then(refRotOnly).Frame().Pose;
                            var targetPose=new Pose(vr.X,vr.Y,refFrame.Pose.Z+step.Value,rotPose.Rx,rotPose.Ry,rotPose.Rz);
                            var kind=Math.Abs(step.Value)<1e-6?"MoveL":"MoveJ";
                            var posOnly=robotDev.Robot!.JointPositions.Length==3;
                            var move=MoveCartesian(f.RobotId,new(targetPose,vr.Frame,kind,f.SpeedPercent,posOnly),revision,flowOwner);
                            flowCommand=move.Runtime.Robots.Single(r=>r.DeviceId==f.RobotId).CommandId;stepStarted=true;
                        }
                        var vMotion=motions[f.RobotId];
                        if(vMotion.CommandId!=flowCommand||vMotion.Status is "Cancelled" or "Failed")throw new DomainException(vMotion.ErrorCode??"CellCancelled",vMotion.Message??"视觉引导运动被中断。");
                        done=vMotion.Status=="Completed";break;
                    case "MoveStation":
                        if(!stepStarted){
                            var st=f.Station??throw new DomainException("InvalidCellSequence","未配置多工位料盘。");
                            var totalSlots=st.Rows*st.Cols;
                            int targetSlot;
                            if(activeStationSlot.HasValue){targetSlot=activeStationSlot.Value;}
                            else if(!InstrumentAt(f.GripperId).Part.HasValue&&step.Value>0&&stationSlots.Count>0){
                                // Post-release retract above the most recently placed slot
                                targetSlot=stationSlots.Keys.Max();
                            }else{
                                targetSlot=Enumerable.Range(0,totalSlots).FirstOrDefault(i=>!stationSlots.ContainsKey(i),-1);
                                if(targetSlot<0)throw new DomainException("StationFull",$"料盘工位已全部占满（{stationSlots.Count}/{totalSlots}），请先清空工位。");
                                activeStationSlot=targetSlot;
                            }
                            var targetPose=ComputeStationSlotPose(f,step.PointId!.Value,targetSlot,step.Value);
                            var kind=Math.Abs(step.Value)<1e-6?"MoveL":"MoveJ";
                            var posOnly=Find(f.RobotId).Robot!.JointPositions.Length==3;
                            var move=MoveCartesian(f.RobotId,new(targetPose,"base",kind,f.SpeedPercent,posOnly),revision,flowOwner);
                            flowCommand=move.Runtime.Robots.Single(r=>r.DeviceId==f.RobotId).CommandId;stepStarted=true;
                        }
                        var sMotion=motions[f.RobotId];
                        if(sMotion.CommandId!=flowCommand||sMotion.Status is "Cancelled" or "Failed")throw new DomainException(sMotion.ErrorCode??"CellCancelled",sMotion.Message??"工位码放运动被中断。");
                        done=sMotion.Status=="Completed";break;
                }
                if(!done)break;
                flowIndex=nextIndex??(flowIndex+1);stepElapsed=0;stepStarted=false;
                if(flowIndex>=f.Steps.Length){
                    cycleCount++;activeStationSlot=null;
                    var palletFull=f.Station is not null&&stationSlots.Count>=f.Station.Rows*f.Station.Cols;
                    if(!palletFull&&(f.MaxCycles==0||cycleCount<f.MaxCycles)){
                        flowIndex=0;flowSensorBaseline=InstrumentAt(f.SensorId).Edges;flowTrigger=triggerSequence;ResetVision();
                        flowMessage=$"第 {cycleCount} 轮完成，进入第 {cycleCount+1} 轮";
                    }else{
                        flowStatus="Completed";stepMode=false;pauseRequested=false;pausedBelts.Clear();
                        flowMessage=palletFull?$"料盘已码满（{stationSlots.Count}/{f.Station!.Rows*f.Station.Cols}），流程已完成。":
                            InstrumentAt(f.GripperId).Part.HasValue?"流程已完成，夹爪仍持有工件。":"流程已完成，夹爪已释放。";
                        controls.Remove(f.RobotId);foreach(var s in instruments.Values){s.Speed=0;s.Owner=null;}
                        break;
                    }
                }
                if(stepMode||pauseRequested){
                    FreezeBeltsForPause();flowStatus="Paused";stepMode=false;pauseRequested=false;
                    flowMessage=$"已暂停（下一步：{f.Steps[flowIndex].Name}）";
                    break;
                }
                if(step.Action is "Jump"&&++jumps>16)throw new DomainException("CellLoopLimit","连续跳转超过 16 次，已拦截死循环。");
                if(step.Action is not "Jump")break;
            }
        }catch(DomainException ex){StopCell(ex.Message);flowStatus="Failed";flowError=ex.Code;flowMessage=ex.Message;}
    }
}
