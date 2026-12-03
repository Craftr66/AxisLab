using AxisLab.Core;
using System.Text.Json;
try {
var root=Path.GetFullPath(Path.Combine("artifacts","workcell-checks",Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);
var checks=0;
void Check(bool valid,string label){if(!valid)throw new Exception(label);Console.WriteLine("PASS: "+label);checks++;}
void Reject(Action action,string code){try{action();throw new Exception("Expected "+code);}catch(DomainException e){Check(e.Code==code,code);}}
var original=JsonSerializer.Deserialize<ProjectDocument>(File.ReadAllText("04_开发与测试/samples/oriented-positioning.scene.json"),Catalog.Json)!;
var robot=original.Devices.Single(d=>d.Robot is not null) with {Id=Guid.NewGuid()};
robot=robot with{Robot=robot.Robot! with{JointPositions=[0,-15,30,0,75,0]}};
var pick=RobotModels.Forward(robot.Robot!,robot.Robot!.JointPositions).Tcp.Pose;
var belt=new Device(Guid.NewGuid(),"mechanism.conveyor","进料传送带",2,null,new(pick.X-30,pick.Y,pick.Z-45),new(SizeX:280,SizeY:160,SizeZ:50),Conveyor:new(90));
var camera=new Device(Guid.NewGuid(),"camera.pinhole","顶部定位相机",3,null,new(pick.X,pick.Y,850,180),new());
var sensor=new Device(Guid.NewGuid(),"sensor.photoelectric","到位光电",4,belt.Id,new(52,0,45),new(SizeX:4,SizeY:180,SizeZ:20),Photoelectric:new(camera.Id,belt.Id));
var gripper=new Device(Guid.NewGuid(),"tool.gripper","TCP 平行夹爪",5,robot.Id,new(0,0,0,0,90),new(SizeX:80,SizeY:60,SizeZ:60),AttachmentFrameId:"tool",Gripper:new(15));
var part=new Device(Guid.NewGuid(),"material.workpiece","待抓取工件",6,belt.Id,new(-110,0,45),new(SizeX:40,SizeY:40,SizeZ:40));
var station=new Device(Guid.NewGuid(),"geometry.box","放料工位",7,null,new(pick.X-40,pick.Y+230,(pick.Z-20)/2),new(SizeX:130,SizeY:130,SizeZ:pick.Z-20));
var store=new ProjectStore(root);store.Import(new(8,Guid.NewGuid(),"AxisLab 光电停带示教取放",8,[robot,belt,camera,sensor,gripper,part,station],[]),store.Get().Revision);
var poses=new[]{pick with{Z=pick.Z+80},pick,pick with{Z=pick.Z+100},pick with{X=pick.X-40,Y=pick.Y+230,Z=pick.Z+100},pick with{X=pick.X-40,Y=pick.Y+230},pick with{X=pick.X-40,Y=pick.Y+230,Z=pick.Z+100}};
string[] names=["01 取料接近","02 取料","03 抬升","04 放料接近","05 放料","06 退回"];
var points=new List<Guid>();
for(int i=0;i<poses.Length;i++){
 store.MoveCartesian(robot.Id,new(poses[i],SpeedPercent:60),store.Get().Revision);
 for(int n=0;store.GetRuntime().Robots[0].Status=="Running"&&n<10000;n++)store.AdvanceMotions(.02);
 Check(store.GetRuntime().Robots[0].Status=="Completed","reachable taught point "+(i+1));
 var state=store.RecordTeachPoint(robot.Id,names[i],"base",store.Get().Revision);points.Add(state.Project.TeachPoints!.Last().Id);
}
store.GeneratePickPlace(robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,points.ToArray(),50,store.Get().Revision);
var fixture=store.Get().Project;
if(args.Contains("--generate")){File.WriteAllText("samples/workcell-pick-place.scene.json",JsonSerializer.Serialize(fixture,Catalog.Json));Console.WriteLine("Generated samples/workcell-pick-place.scene.json");}
Check(fixture.CellSequence!.Steps.Any(s=>s.Action=="WaitSensor")&&fixture.CellSequence.Steps.Count(s=>s.Action=="MoveTeach")==6,"generated flow includes I/O and six real taught points");
var saved=store.Save("AxisLab 光电停带示教取放",store.Get().Revision);var reopened=new ProjectStore(root);reopened.Open(saved.Project.Id.ToString("D"),reopened.Get().Revision);
Check(reopened.Get().Project.CellSequence!.Id==fixture.CellSequence.Id,"flow and instrument bindings persist without WPF");
store.StartCell();Reject(()=>store.SetConveyor(belt.Id,0),"CellActive");Reject(()=>store.Update(sensor.Id,sensor,store.Get().Revision),"CellActive");
var sawHeld=false;long lastTrigger=0;
for(int n=0;n<20000&&store.GetRuntime().Cell!.Status=="Running";n++){
 store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);
 foreach(var e in store.PendingTriggers()){lastTrigger=e.Sequence;store.UpdateTrigger(e.Sequence,Guid.NewGuid(),Guid.NewGuid(),"Completed");}
 var runtime=store.GetRuntime();sawHeld|=runtime.Instruments!.Single(s=>s.DeviceId==gripper.Id).PartId==part.Id;
}
var result=store.GetRuntime();
Check(result.Cell!.Status=="Completed","internal taught pick/place reaches completion: "+result.Cell.Message);
Check(sawHeld&&!result.Instruments!.Single(s=>s.DeviceId==gripper.Id).PartId.HasValue,"workpiece is attached while gripping and released at station");
var placed=result.Devices.Single(d=>d.DeviceId==part.Id).World.Pose;
Check(Math.Abs(placed.X-poses[4].X)<2&&Math.Abs(placed.Y-poses[4].Y)<2&&Math.Abs(placed.Z-poses[4].Z)<2,"actual runtime workpiece reaches station without teleport at pickup");
Check(lastTrigger>0&&store.TriggerEvents(camera.Id).Length==1&&result.Instruments!.Single(s=>s.DeviceId==sensor.Id).RisingEdges==1,"one rising edge triggers one exposure and stops belt");
Check(result.Robots[0].ControlOwnerId is null&&result.Instruments!.All(s=>!s.Running),"successful cycle releases control and stops belt");
store.ResetCell();store.StartCell();store.AdvanceIndustrial(.02);store.StopCell();Check(store.GetRuntime().Cell!.Status=="Cancelled"&&store.GetRuntime().Instruments!.All(s=>!s.Running),"stop cancels waiting flow and stops devices");
store.ResetCell();store.SetGripper(gripper.Id,true);Check(store.GetRuntime().Instruments!.Single(s=>s.DeviceId==gripper.Id).PartId is null,"empty close never invents or teleports a workpiece");store.SetGripper(gripper.Id,false);
store.StartCell();for(int n=0;n<3000&&store.PendingTriggers().Length==0;n++){store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);}var failed=store.PendingTriggers().Single();store.UpdateTrigger(failed.Sequence,null,null,"Failed","test-render-failure");store.AdvanceIndustrial(.1);
Check(store.GetRuntime().Cell!.Status=="Failed"&&store.GetRuntime().Instruments!.All(s=>!s.Running),"failed camera trigger stops the cycle with an explicit failure");

// --- v2.2 Vision Pick-and-Place Closed-Loop Checks ---
store.ResetCell();
// Move workpiece laterally (+30mm Y) and rotate (+35 deg Rz) so fixed teaching would miss (>15mm graspRange)
var shiftedPart=store.Get().Project.Devices.Single(d=>d.Id==part.Id);
store.Update(part.Id,shiftedPart with{Transform=shiftedPart.Transform with{Y=30,Rz=35}},store.Get().Revision);
store.GenerateVisionPickPlace(robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,points.ToArray(),50,store.Get().Revision);
var vSeq=store.Get().Project.CellSequence!;
Check(vSeq.Steps.Length==14&&vSeq.Steps.Any(s=>s.Action=="WaitVision")&&vSeq.Steps.Count(s=>s.Action=="MoveVision")==3,"generated vision flow has 14 steps with WaitVision and 3 MoveVision actions");

var vCap=new CaptureService(store);var vBridge=new CommunicationService(store,vCap);vBridge.SetListener("127.0.0.1",1502,true);
var vc=vBridge.Connect();
ushort[] ReadRegs(ushort addr,ushort count){
 var pdu=new byte[5];pdu[0]=3;System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(1),addr);System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(3),count);
 var resp=vBridge.Process(vc,pdu);if(resp[0]!=3)throw new Exception("Read exception "+resp[1]);
 return Enumerable.Range(0,count).Select(i=>System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(resp.AsSpan(2+i*2))).ToArray();
}
void WriteRegs(ushort addr,ushort[] vals){
 var pdu=new byte[6+vals.Length*2];pdu[0]=16;System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(1),addr);System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(3),(ushort)vals.Length);pdu[5]=(byte)(vals.Length*2);
 ModbusProtocol.Words(vals).CopyTo(pdu,6);var resp=vBridge.Process(vc,pdu);if(resp[0]!=16)throw new Exception("Write exception "+resp[1]);
}
uint modbusSeq=0;
ushort[] SendVision(uint reqId,bool ok,double x,double y,double rz,uint trigSeq=0){
 var head=ReadRegs(0,120);var bank=new ushort[28];bank[0]=14;bank[1]=(ushort)(ok?1:0);
 ModbusProtocol.PutFloat(bank,4,x);ModbusProtocol.PutFloat(bank,6,y);ModbusProtocol.PutFloat(bank,8,rz);
 ModbusProtocol.Put32(bank,10,reqId);ModbusProtocol.Put32(bank,12,trigSeq);
 Array.Copy(head,4,bank,18,4);Array.Copy(head,98,bank,22,2);
 WriteRegs(202,bank);var pair=new ushort[2];ModbusProtocol.Put32(pair,0,++modbusSeq);WriteRegs(232,pair);return ReadRegs(0,32);
}
WriteRegs(200,[(ushort)robot.DeviceNumber]);
Check(ReadRegs(0,124)[2]==0x0204&&ReadRegs(0,124)[123]==5,"Modbus header reports v2.4 (0x0204) and extension level 5");

void RunUntilWaitVision(){
 store.StartCell();
 for(int n=0;n<6000&&store.GetRuntime().Cell!.Status=="Running";n++){
  store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);
  foreach(var e in store.PendingTriggers())store.UpdateTrigger(e.Sequence,Guid.NewGuid(),Guid.NewGuid(),"Completed");
  if(store.GetRuntime().Cell!.Vision?.Status=="Waiting")break;
 }
}
RunUntilWaitVision();
var vRegs=ReadRegs(192,6);var req1=ModbusProtocol.U32(vRegs,0);var trig1=ModbusProtocol.U32(vRegs,2);
Check(req1>0&&trig1>0&&vRegs[4]==1,"WaitVision exposes RequestId, TriggerSequence, and Waiting status via Modbus 192-197");

// Rejection tests before valid result
Check(SendVision(req1+99,true,0,0,0,trig1)[16]==48,"stale/mismatched RequestId is rejected (VisionStaleRequest=48)");
Check(SendVision(req1,true,0,0,0,trig1+99)[16]==49,"mismatched TriggerSequence is rejected (VisionFrameMismatch=49)");
Check(SendVision(req1,true,9999,0,0,trig1)[16]==53,"out-of-range vision coordinates are rejected (InvalidVisionResult=53)");

// Submit actual shifted & rotated workpiece position (in robot base frame)
var actualPartWorld=store.GetRuntime().Devices.Single(d=>d.DeviceId==part.Id).World.Pose;
var acceptedRes=SendVision(req1,true,actualPartWorld.X,actualPartWorld.Y,actualPartWorld.Rz,trig1);
Check(acceptedRes[15]==3&&ReadRegs(192,6)[4]==2,"valid Modbus Opcode 14 vision result is accepted");
Check(SendVision(req1,true,actualPartWorld.X,actualPartWorld.Y,actualPartWorld.Rz,trig1)[16]==50,"duplicate submission for same RequestId is rejected (VisionDuplicateResult=50)");

var sawVisionHeld=false;
for(int n=0;n<20000&&store.GetRuntime().Cell!.Status=="Running";n++){
 store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);
 sawVisionHeld|=store.GetRuntime().Instruments!.Single(s=>s.DeviceId==gripper.Id).PartId==part.Id;
}
var vResult=store.GetRuntime();
Check(vResult.Cell!.Status=="Completed","vision-guided pick/place completes for shifted & rotated workpiece: "+vResult.Cell.Message);
var vPlaced=vResult.Devices.Single(d=>d.DeviceId==part.Id).World.Pose;
Check(sawVisionHeld&&Math.Abs(vPlaced.X-poses[4].X)<2&&Math.Abs(vPlaced.Y-poses[4].Y)<2&&Math.Abs(vPlaced.Rz)<1,"shifted & rotated workpiece is gripped, straightened to 0 deg, and delivered accurately to station");

// NG result test
store.ResetCell();RunUntilWaitVision();
var reqNg=ModbusProtocol.U32(ReadRegs(192,6),0);
Check(SendVision(reqNg,false,0,0,0)[15]==3,"NG vision result is accepted into handshake");
store.AdvanceIndustrial(.05);
Check(store.GetRuntime().Cell!.Status=="Failed"&&store.GetRuntime().Cell!.ErrorCode=="VisionNg"&&store.GetRuntime().Robots[0].Status!="Running","NG vision result stops cycle with VisionNg without moving robot");

// Timeout + late result rejection test
store.ResetCell();RunUntilWaitVision();
var reqTimeout=ModbusProtocol.U32(ReadRegs(192,6),0);
for(int n=0;n<800&&store.GetRuntime().Cell!.Status=="Running";n++)store.AdvanceIndustrial(.02);
Check(store.GetRuntime().Cell!.Status=="Failed"&&store.GetRuntime().Cell!.ErrorCode=="VisionTimeout"&&ReadRegs(192,6)[4]==4,"WaitVision timeout stops cycle with VisionTimeout");
Check(SendVision(reqTimeout,true,actualPartWorld.X,actualPartWorld.Y,0)[16]==47,"late vision result after timeout is rejected (VisionNotWaiting=47)");

// Unreachable coordinate interception test
store.ResetCell();RunUntilWaitVision();
var reqFar=ModbusProtocol.U32(ReadRegs(192,6),0);
Check(SendVision(reqFar,true,1500,1500,0)[15]==3,"in-bounds numeric target enters MoveVision precheck");
for(int n=0;n<50&&store.GetRuntime().Cell!.Status=="Running";n++){store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);}
Check(store.GetRuntime().Cell!.Status=="Failed"&&store.GetRuntime().Cell!.ErrorCode=="IkUnreachable","unreachable vision target is blocked by IK precheck");

// --- v2.3 Device Logic Enhancement Checks (Interlock, Step/Pause/Resume, OK/NG Branch, Multi-Cycle) ---
ushort[] SendCellOp(ushort op){
 var head=ReadRegs(0,120);var bank=new ushort[28];bank[0]=op;
 Array.Copy(head,4,bank,18,4);Array.Copy(head,98,bank,22,2);
 WriteRegs(202,bank);var pair=new ushort[2];ModbusProtocol.Put32(pair,0,++modbusSeq);WriteRegs(232,pair);return ReadRegs(0,32);
}
// 1. Strict fault interlock: Failed -> Start/Step rejected (CellFaulted=55) until ClearCellFault (Opcode 18)
Check(SendCellOp(12)[16]==55,"faulted cell blocks StartCell until fault is cleared (CellFaulted=55)");
Check(SendCellOp(17)[16]==55,"faulted cell blocks StepCell until fault is cleared (CellFaulted=55)");
var partBeforeClear=store.GetRuntime().Devices.Single(d=>d.DeviceId==part.Id).World.Pose;
Check(SendCellOp(18)[15]==3&&store.GetRuntime().Cell!.Status=="Idle","ClearCellFault (Opcode 18) clears fault back to Idle");
var partAfterClear=store.GetRuntime().Devices.Single(d=>d.DeviceId==part.Id).World.Pose;
Check(Math.Abs(partBeforeClear.X-partAfterClear.X)<1e-6,"ClearCellFault does not teleport workpiece");

// 2. Single-step, Pause (Opcode 15), Resume (Opcode 16)
store.ResetCell();
Check(SendCellOp(17)[15]==3,"StepCell (Opcode 17) starts flow in single-step mode");
store.AdvanceIndustrial(.02);
Check(store.GetRuntime().Cell!.Status=="Paused"&&store.GetRuntime().Cell!.StepIndex==2&&ReadRegs(124,4)[0]==5,"single step completes step 1 and pauses at step 2 (Modbus 124=5)");
Check(SendCellOp(17)[15]==3,"second StepCell advances conveyor step");
store.AdvanceIndustrial(.02);
Check(store.GetRuntime().Cell!.Status=="Paused"&&store.GetRuntime().Cell!.StepIndex==3&&!store.GetRuntime().Instruments!.Single(s=>s.DeviceId==belt.Id).Running,"belt is safely frozen while paused");
Check(SendCellOp(16)[15]==3&&store.GetRuntime().Cell!.Status=="Running"&&store.GetRuntime().Instruments!.Single(s=>s.DeviceId==belt.Id).Running,"ResumeCell (Opcode 16) restores belt and continues execution");
Check(SendCellOp(15)[15]==3&&store.GetRuntime().Cell!.Status=="Paused"&&!store.GetRuntime().Instruments!.Single(s=>s.DeviceId==belt.Id).Running,"PauseCell (Opcode 15) freezes belt and enters Paused");
store.StopCell();

// 3. OK/NG Branch Vision Flow (19 steps: OK pick/place vs NG belt reject)
store.ResetCell();
store.GenerateVisionBranchPickPlace(robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,points.ToArray(),50,store.Get().Revision);
var branchSeq=store.Get().Project.CellSequence!;
Check(branchSeq.Steps.Length==19&&branchSeq.Steps.Any(s=>s.Action=="Jump")&&branchSeq.Steps.Any(s=>s.Action=="WaitIo"),"generated OK/NG branch flow has 19 steps with Jump and WaitIo");

// 3a. NG path: should NOT fault, should route to NG_PASS, convey past sensor, and complete with NgCount=1
RunUntilWaitVision();
var reqBranchNg=ModbusProtocol.U32(ReadRegs(192,6),0);
Check(SendVision(reqBranchNg,false,0,0,0)[15]==3,"branch flow accepts NG result");
for(int n=0;n<10000&&store.GetRuntime().Cell!.Status=="Running";n++){store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);}
var ngState=store.GetRuntime();
var cRegsNg=ReadRegs(198,2);
Check(ngState.Cell!.Status=="Completed"&&ngState.Cell.NgCount==1&&ngState.Cell.OkCount==0&&ngState.Cell.CycleCount==1,"NG branch rejects part via belt and completes without fault");
Check(cRegsNg[0]==1&&cRegsNg[1]==(1<<8),"Modbus 198-199 expose CycleCount=1 and NgCount=1, OkCount=0");

// 3b. OK path: should pick & place shifted part, Jump over NG_PASS to END, complete with OkCount=1
store.ResetCell();RunUntilWaitVision();
var reqBranchOk=ModbusProtocol.U32(ReadRegs(192,6),0);
var okPartWorld=store.GetRuntime().Devices.Single(d=>d.DeviceId==part.Id).World.Pose;
Check(SendVision(reqBranchOk,true,okPartWorld.X,okPartWorld.Y,okPartWorld.Rz)[15]==3,"branch flow accepts OK result");
for(int n=0;n<20000&&store.GetRuntime().Cell!.Status=="Running";n++){store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);}
var okState=store.GetRuntime();
var cRegsOk=ReadRegs(198,2);
Check(okState.Cell!.Status=="Completed"&&okState.Cell.OkCount==1&&okState.Cell.NgCount==0&&okState.Cell.CycleCount==1,"OK branch picks & places part and jumps over NG path");
Check(cRegsOk[0]==1&&cRegsOk[1]==1,"Modbus 198-199 expose CycleCount=1 and OkCount=1");

// 4. Multi-cycle loop (MaxCycles=2) & invalid jump target validation
store.ResetCell();
var loopSeq=new CellSequence(Guid.NewGuid(),"两轮循环验证",robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,[
 new("打开夹爪","Grip",gripper.Id,Value:0,Label:"S"),
 new("短延时","Delay",Value:0.05,Timeout:5),
 new("再打开","Grip",gripper.Id,Value:0)
],50,MaxCycles:2);
store.SetCellSequence(loopSeq,store.Get().Revision);
store.StartCell();
for(int n=0;n<200&&store.GetRuntime().Cell!.Status=="Running";n++)store.AdvanceIndustrial(.02);
Check(store.GetRuntime().Cell!.Status=="Completed"&&store.GetRuntime().Cell!.CycleCount==2,"MaxCycles=2 completes two full cycles automatically");
var badJump=loopSeq with{Steps=[new("坏跳转","Jump",TargetLabel:"NON_EXISTENT")]};
Reject(()=>store.SetCellSequence(badJump,store.Get().Revision),"InvalidCellSequence");

// --- v2.4 Multi-Workpiece, Queue Spacing, 2x2 Palletizing & Vision Sorting Checks ---
store.ResetCell();
// Keep workpiece visible at belt entry (never dimmed in tree; editing immediately reflects on screen & Cycle 1)
var tplPart=store.Get().Project.Devices.Single(d=>d.Id==part.Id);
store.Update(part.Id,tplPart with{Visible=true,Transform=new(-110,0,45)},store.Get().Revision);
var tblDev=store.Get().Project.Devices.Single(d=>d.Id==station.Id);
store.Update(station.Id,tblDev with{Parameters=tblDev.Parameters with{SizeX=150,SizeY=150}},store.Get().Revision);
foreach(var tp in store.Get().Project.TeachPoints!)store.EditTeachPoint(tp.Id,tp.Name,"revalidate",store.Get().Revision);

// 1. Queue spacing check: static entry blocks direct spawn; moving it clears entry for second part, preserving 20mm gap
Reject(()=>store.SpawnPartOnConveyor(belt.Id),"FeederBlocked");
store.SetConveyor(belt.Id,90);
for(int n=0;n<60;n++)store.AdvanceIndustrial(.02); // advance ~108mm so entry clears
store.SpawnPartOnConveyor(belt.Id);
for(int n=0;n<200;n++)store.AdvanceIndustrial(.02); // drive both until front stops at belt end
var leadX=store.GetRuntime().Devices.Single(d=>d.DeviceId==part.Id).World.Pose.X;
var trailX=store.GetRuntime().Parts!.Single().World.Pose.X;
Check(leadX-trailX>=59.5,"conveyor queue preserves 20mm minimum gap without overlapping");
store.SetConveyor(belt.Id,0);

// 2. 2x2 Taught Auto-Feeding Palletizing (1 visible initial part + 3 auto-spawned parts = 4 slots full)
store.ResetCell();
store.GeneratePalletizing(robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,points.ToArray(),50,store.Get().Revision,visionGuided:false,rows:2,cols:2,pitchX:56,pitchY:56,randomY:0,randomRz:0);
if(args.Contains("--generate-demos")){
 File.WriteAllText("04_开发与测试/samples/workcell-palletizing.scene.json",JsonSerializer.Serialize(store.Get().Project with{Name="AxisLab 2×2 多件连续码垛演示"},Catalog.Json));
 Console.WriteLine("Generated workcell-palletizing.scene.json");
}
store.StartCell();
var stationPauseRequested=false;var stationPausedAfterMove=false;
for(int n=0;n<80000&&store.GetRuntime().Cell!.Status=="Running";n++){
 store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);
 foreach(var e in store.PendingTriggers())store.UpdateTrigger(e.Sequence,Guid.NewGuid(),Guid.NewGuid(),"Completed");
 var rt=store.GetRuntime();
 if(!stationPauseRequested&&rt.Cell!.Status=="Running"&&rt.Robots.Single(r=>r.DeviceId==robot.Id).Status=="Running"&&
    store.Get().Project.CellSequence!.Steps[rt.Cell.StepIndex-1].Action=="MoveStation"){
  store.PauseCell();
  Check(store.GetRuntime().Cell is {Status:"Running",PauseRequested:true},"pause during MoveStation is deferred while the robot is moving");
  stationPauseRequested=true;
 }
 if(stationPauseRequested&&rt.Cell!.Status=="Paused"){
  Check(rt.Robots.Single(r=>r.DeviceId==robot.Id).Status=="Completed","workcell enters Paused only after MoveStation completes");
  stationPausedAfterMove=true;
  store.ResumeCell();
 }
}
Check(stationPauseRequested&&stationPausedAfterMove,"palletizing exercise reached and resumed the deferred station pause");
var palRes=store.GetRuntime();
Check(palRes.Cell!.Status=="Completed"&&palRes.Cell.Message.Contains("料盘已码满"),"2x2 palletizing auto-feeds 4 parts and stops cleanly when full: "+palRes.Cell.Message);
Check(palRes.Cell.Station is {Occupied:4,Total:4}&&palRes.Cell.CycleCount==4,"all 4 pallet slots are occupied across 4 cycles");
var allSlotPoses=palRes.Cell.Station!.Slots.Select(s=>{
 var pose=s.PartId==part.Id?palRes.Devices.Single(d=>d.DeviceId==part.Id).World.Pose:palRes.Parts!.Single(p=>p.Id==s.PartId).World.Pose;
 return Math.Abs(pose.X-s.TargetPose.X)<2&&Math.Abs(pose.Y-s.TargetPose.Y)<2;
}).All(x=>x);
Check(allSlotPoses,"all 4 placed parts match their distinct 2x2 slot coordinates within 2mm");
var occupiedSequence=store.Get().Project.CellSequence!;
var resizedSequence=occupiedSequence with{Station=occupiedSequence.Station! with{Rows=1,Cols=1}};
Reject(()=>store.SetCellSequence(resizedSequence,store.Get().Revision),"StationOccupied");
Reject(()=>store.GeneratePalletizing(robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,points.ToArray(),50,store.Get().Revision,rows:1,cols:1),"StationOccupied");
Check(store.Get().Project.CellSequence!.Station is {Rows:2,Cols:2}&&store.GetRuntime().Cell!.Station is {Occupied:4,Total:4},
 "rejected geometry change leaves original settings and occupied slots intact");

// 3. Full pallet protection: starting another cycle on full pallet fails with StationFull
store.StartCell();
for(int n=0;n<20000&&store.GetRuntime().Cell!.Status=="Running";n++){
 store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);
 foreach(var e in store.PendingTriggers())store.UpdateTrigger(e.Sequence,Guid.NewGuid(),Guid.NewGuid(),"Completed");
}
Check(store.GetRuntime().Cell!.Status=="Failed"&&store.GetRuntime().Cell!.ErrorCode=="StationFull","attempting to place into full pallet fails cleanly with StationFull");
store.ClearCellFault();
store.ClearStation();
Check(store.GetRuntime().Cell!.Station!.Occupied==0,"ClearStation empties all pallet slots");
store.GeneratePalletizing(robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,points.ToArray(),50,store.Get().Revision,rows:1,cols:1);
Check(store.GetRuntime().Cell!.Station is {Occupied:0,Total:1},"pallet resize succeeds after clearing occupied slots");

// 4. Vision Random-Feeder Sorting + Palletizing (visible initial rotated part + random-offset spawned parts)
store.ResetCell();
var vsPart=store.Get().Project.Devices.Single(d=>d.Id==part.Id);
store.Update(part.Id,vsPart with{Visible=true,Transform=new(-110,15,45,0,0,25)},store.Get().Revision);
store.GeneratePalletizing(robot.Id,belt.Id,sensor.Id,gripper.Id,camera.Id,points.ToArray(),50,store.Get().Revision,visionGuided:true,rows:2,cols:2,pitchX:56,pitchY:56,randomY:22,randomRz:90);
if(args.Contains("--generate-demos")){
 File.WriteAllText("04_开发与测试/samples/workcell-vision-sorting.scene.json",JsonSerializer.Serialize(store.Get().Project with{Name="AxisLab 视觉随机来料分拣码垛演示"},Catalog.Json));
 Console.WriteLine("Generated workcell-vision-sorting.scene.json");
}
store.StartCell();
var sentNg=0;var sentOk=false;Guid? rejectedDynamic=null;
for(int n=0;n<50000&&store.GetRuntime().Cell!.Status=="Running";n++){
 store.AdvanceMotions(.02);store.AdvanceIndustrial(.02);
 foreach(var e in store.PendingTriggers())store.UpdateTrigger(e.Sequence,Guid.NewGuid(),Guid.NewGuid(),"Completed");
 var rt=store.GetRuntime();
 if(rt.Cell!.Vision?.Status=="Waiting"){
  var rid=rt.Cell.Vision.RequestId;
  var detectedPart=rt.Instruments!.Single(s=>s.DeviceId==sensor.Id).PartId;
  if(sentNg<2){
   if(sentNg==0)Check(detectedPart==part.Id,"the initial editable static part is the first NG reject");
   else{
    Check(detectedPart.HasValue&&rt.Parts!.Any(p=>p.Id==detectedPart),"second consecutive NG rejects a dynamically fed part");
    rejectedDynamic=detectedPart;
   }
   SendVision(rid,false,0,0,0);sentNg++;
  }
  else if(!sentOk){
   var targetDyn=rt.Parts!.Single(p=>p.Id==detectedPart);
   SendVision(rid,true,targetDyn.World.Pose.X,targetDyn.World.Pose.Y,targetDyn.World.Pose.Rz);sentOk=true;
  }
 }
 if(rt.Cell!.Station!.Occupied==1&&rt.Cell.CycleCount>=3){store.StopCell();break;}
}
var vsRt=store.GetRuntime();
Check(sentNg==2&&sentOk&&vsRt.Cell!.Status=="Cancelled"&&vsRt.Cell.CycleCount==3&&vsRt.Cell.NgCount==2&&vsRt.Cell.OkCount==1&&vsRt.Cell.Station!.Occupied==1,
 "two consecutive NG parts clear the belt and do not prevent the following OK cycle: "+vsRt.Cell!.Message);
Check(rejectedDynamic.HasValue&&vsRt.Parts!.All(p=>p.Id!=rejectedDynamic),"rejected dynamic workpiece leaves runtime at the belt end");
var vsPlacedPose=vsRt.Parts!.Single(p=>p.State=="Placed").World.Pose;
Check(Math.Abs(vsPlacedPose.Rz)<1,"vision sorting straightens random-rotated OK part to 0 deg in slot #1");

File.WriteAllText(Path.Combine(root,"results.json"),JsonSerializer.Serialize(new{success=true,checks,placed,vPlaced},Catalog.Json));Console.WriteLine($"{checks} workcell checks passed. Artifacts: {root}");

} catch(Exception ex){Console.Error.WriteLine(ex.ToString());Environment.ExitCode=1;}
