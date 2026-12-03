import {escape} from './icons';
import type {Snapshot,RuntimeSnapshot,CellSequence,CellStep} from './types';
async function request<T>(path:string,method='GET',body?:unknown):Promise<T>{
 const r=await fetch('/api/v1'+path,{method,headers:body===undefined?{}:{'Content-Type':'application/json'},body:body===undefined?undefined:JSON.stringify(body),signal:AbortSignal.timeout(30000)});
 const data=await r.json();if(!r.ok)throw new Error(data.message??'请求失败');return data;
}
const actions:Record<string,string>={Conveyor:'传送带速度',SpawnPart:'入口自动供料',WaitSensor:'等待光电上升沿',WaitIo:'等待 I/O 电平',WaitCapture:'等待相机图像',WaitVision:'等待视觉定位结果',Grip:'夹爪开合',MoveTeach:'运动到示教点',MoveVision:'视觉引导运动',MoveStation:'工位码放运动',Delay:'延时',Jump:'跳转到标签'};
const statuses:Record<string,string>={Idle:'待机',Running:'运行中',Paused:'已暂停',Completed:'已完成',Cancelled:'已停止',Failed:'故障（待复位）'};
const visionStatuses:Record<string,string>={Idle:'待机',Waiting:'等待视觉结果',ReceivedOk:'已收到 OK',ReceivedNg:'判定 NG',Timeout:'等待超时',Rejected:'已拒收'};
export class WorkcellPanel{
 private snapshot?:Snapshot;private key='';private draft?:CellSequence;
 constructor(private element:HTMLElement,private notify:(m:string,error?:boolean)=>void,private refresh:()=>Promise<void>){}
 setSnapshot(s:Snapshot){
  this.snapshot=s;const key=s.sessionId+':'+s.revision;
  if(key!==this.key){this.key=key;this.draft=s.project.cellSequence?structuredClone(s.project.cellSequence):undefined;this.draw();}
  this.update(s.runtime);
 }
 private async run(action:()=>Promise<unknown>){try{await action();await this.refresh();}catch(e){this.notify(e instanceof Error?e.message:'操作失败',true);}}
 update(runtime:RuntimeSnapshot){
  const cell=runtime.cell;const state=this.element.querySelector<HTMLElement>('#cell-state');
  if(state&&cell)state.textContent=(statuses[cell.status]??cell.status)+' · '+cell.stepIndex+'/'+cell.stepCount+' · '+cell.message;
  const counters=this.element.querySelector<HTMLElement>('#cell-counters');
  if(counters&&cell){
   const max=cell.maxCycles===0?'∞':String(cell.maxCycles??1);
   const stInfo=cell.station?`<span>料盘 <strong>${cell.station.occupied}/${cell.station.total}</strong></span>`:'';
   const ppm=cell.partsPerMinute&&cell.partsPerMinute>0?`<span>节拍 <strong>${cell.partsPerMinute.toFixed(1)} 件/分</strong></span>`:'';
   counters.innerHTML=`<span>循环 <strong>${cell.cycleCount??0} / ${max}</strong></span>${stInfo}<span>在途 <strong>${cell.activePartsOnBelt??0}</strong></span><span>视觉 OK <strong>${cell.okCount??0}</strong></span><span>视觉 NG <strong>${cell.ngCount??0}</strong></span>${ppm}`+(cell.errorCode?`<span style="color:#ff8686">故障码 <strong>${escape(cell.errorCode)}</strong></span>`:'');
  }
  const grid=this.element.querySelector<HTMLElement>('#cell-station-grid');
  if(grid){
   const st=cell?.station;
   if(!st){grid.innerHTML='';}else{
    grid.style.gridTemplateColumns=`repeat(${st.cols}, minmax(60px, 1fr))`;
    grid.innerHTML=st.slots.map(s=>`<div class="station-slot ${s.partId?'occupied':st.activeSlot===s.index?'active':''}">#${s.index+1} ${s.partId?'已放'+(s.partSerial?' #'+s.partSerial:''):st.activeSlot===s.index?'码放中':'空位'}</div>`).join('');
   }
  }
  const vState=this.element.querySelector<HTMLElement>('#cell-vision-state');
  if(vState&&cell?.vision){const v=cell.vision;const target=v.result&&v.result.ok?` · 目标(${v.result.x.toFixed(1)}, ${v.result.y.toFixed(1)}, ${v.result.rz.toFixed(1)}°) [${v.result.frame}]`:'';vState.textContent='视觉握手：'+(visionStatuses[v.status]??v.status)+(v.requestId?' · 请求 #'+v.requestId+' / 触发 #'+v.triggerSequence:'')+target+(v.message?' · '+v.message:'');}
  for(const item of runtime.instruments??[]){
   const line=this.element.querySelector<HTMLElement>('[data-io-state="'+item.deviceId+'"]');
   const dev=this.snapshot?.project.devices.find(d=>d.id===item.deviceId);
   if(line){
    const active=dev?.conveyor?item.running:dev?.photoelectric?item.input:dev?.gripper?item.closed:false;
    const dot=`<i class="io-dot ${active?(dev?.photoelectric?'warn':'on'):''}"></i>`;
    const text=item.running?'运行 '+item.speed.toFixed(0)+' mm/s':dev?.photoelectric?'DI '+(item.input?'1 · 已遮挡':'0 · 未遮挡')+' / 上升沿 '+item.risingEdges:dev?.gripper?(item.closed?'闭合':'打开')+(item.partId?' · 已夹持':' · 无工件'):'已停止';
    line.innerHTML=dot+text;
   }
  }
  const st=cell?.status??'Idle';
  const running=st==='Running',paused=st==='Paused',faulted=st==='Failed';
  const busy=!!(running||paused||runtime.robots.some(r=>r.status==='Running'||r.controlOwnerId)||runtime.instruments?.some(i=>i.running));
  this.element.querySelectorAll<HTMLButtonElement|HTMLInputElement|HTMLSelectElement>('[data-config]').forEach(c=>c.disabled=!!busy);
  const btn=(id:string)=>this.element.querySelector<HTMLButtonElement>('#'+id);
  if(btn('cell-start'))btn('cell-start')!.disabled=busy||faulted;
  if(btn('cell-pause'))btn('cell-pause')!.disabled=!running;
  if(btn('cell-resume'))btn('cell-resume')!.disabled=!paused;
  if(btn('cell-step'))btn('cell-step')!.disabled=running||faulted||(!paused&&busy);
  if(btn('cell-clear-fault'))btn('cell-clear-fault')!.disabled=running||paused;
  this.element.querySelectorAll<HTMLTableRowElement>('[data-step]').forEach(row=>{
   const idx=Number(row.getAttribute('data-step'));
   row.classList.toggle('cell-step-active',(running||paused)&&cell?.stepIndex===idx+1);
  });
 }
 private draw(){
  const s=this.snapshot!;const f=this.draft;const devices=s.project.devices;
  const select=(name:string,type:string,id?:string)=>'<select data-config id="'+name+'">'+devices.filter(d=>type==='robot'?!!d.robot:d.typeId===type).map(d=>'<option value="'+d.id+'" '+(d.id===id?'selected':'')+'>'+escape(d.name)+'</option>').join('')+'</select>';
  const teachIds=f?.steps.filter(x=>x.action==='MoveTeach').map(x=>x.pointId)??[];
  const visionRef=f?.steps.find(x=>x.action==='MoveVision')?.pointId??null;
  const stationRef=f?.steps.find(x=>x.action==='MoveStation')?.pointId??null;
  const ids=visionRef&&stationRef?[visionRef,visionRef,visionRef,stationRef,stationRef,teachIds[teachIds.length-1]??null]:
    stationRef&&teachIds.length>=4?[teachIds[0],teachIds[1],teachIds[2],stationRef,stationRef,teachIds[3]]:
    visionRef&&teachIds.length>=3?[visionRef,visionRef,visionRef,teachIds[0],teachIds[1],teachIds[2]]:teachIds;
  this.element.innerHTML='<div class="cell-layout"><section><h3>现场设备监视与控制器</h3><div class="cell-io">'+devices.filter(d=>d.conveyor||d.gripper||d.photoelectric).map(d=>'<div class="cell-io-row"><strong>'+escape(d.name)+' <small>#'+d.deviceNumber+'</small></strong><span data-io-state="'+d.id+'">—</span>'+(d.conveyor?'<button class="btn outline" data-config data-belt="'+d.id+'">启动</button><button class="btn outline" data-belt-stop="'+d.id+'">停止</button><button class="btn outline" data-config data-spawn="'+d.id+'">供料</button>':d.gripper?'<button class="btn outline" data-config data-grip="'+d.id+'" data-close="1">闭合</button><button class="btn outline" data-config data-grip="'+d.id+'" data-close="0">打开</button>':'')+'</div>').join('')+'</div><div class="cell-actions"><button id="cell-start" class="btn primary">运行</button><button id="cell-pause" class="btn outline">暂停</button><button id="cell-resume" class="btn primary">继续</button><button id="cell-step" class="btn outline">单步</button><button id="cell-stop" class="btn danger">停止</button><button id="cell-clear-fault" class="btn outline">故障复位</button><button id="cell-clear-station" class="btn outline" data-config>清空工位</button><button id="cell-reset" class="btn outline" data-config>复位物料</button></div><p id="cell-state"></p><div id="cell-counters" class="cell-counters"></div><div id="cell-station-grid" class="station-grid"></div><p id="cell-vision-state" class="properties-note"></p></section>'+
  '<section><h3>从示教点生成取放 / 码垛流程</h3><div class="cell-selects"><label>机器人'+select('cell-robot','robot',f?.robotId)+'</label><label>传送带'+select('cell-conveyor','mechanism.conveyor',f?.conveyorId)+'</label><label>光电'+select('cell-sensor','sensor.photoelectric',f?.sensorId)+'</label><label>TCP 夹爪'+select('cell-gripper','tool.gripper',f?.gripperId)+'</label><label>触发相机'+select('cell-camera','camera.pinhole',f?.cameraId)+'</label><label>运动速度 %<input data-config id="cell-speed" type="number" min="1" max="100" value="'+(f?.speedPercent??35)+'"></label></div><div class="cell-selects">'+['取料接近','取料/基准','抬升','放料接近','放料/工位基准','退回'].map((label,i)=>'<label>'+label+'<select data-config data-cell-point="'+i+'">'+s.project.teachPoints.map(p=>'<option value="'+p.id+'" '+(p.id===ids[i]?'selected':'')+'>'+escape(p.name)+'</option>').join('')+'</select></label>').join('')+'</div><div class="cell-actions"><button id="cell-generate" data-config class="btn outline">示教取放（13步）</button><button id="cell-generate-vision" data-config class="btn outline">视觉取放（14步）</button><button id="cell-generate-branch" data-config class="btn outline">OK/NG 分支</button><button id="cell-generate-pallet" data-config class="btn primary">2×2 连续码垛</button><button id="cell-generate-vsort" data-config class="btn primary">视觉分拣码垛</button></div><p class="properties-note">码垛流程以“放料/工位基准”为中心自动排布 2×2 料盘，满盘自动停机；视觉分拣码垛带随机偏心与旋转来料。</p></section></div>'+
  '<section class="cell-sequence"><h3>设备动作表 '+(f?'· '+escape(f.name):'')+'</h3><div id="cell-editor"></div></section>';
  this.element.querySelectorAll<HTMLButtonElement>('[data-belt]').forEach(b=>b.onclick=()=>void this.run(()=>request('/instruments/'+b.dataset.belt+'/conveyor','POST',{speed:devices.find(d=>d.id===b.dataset.belt)!.conveyor!.speed})));
  this.element.querySelectorAll<HTMLButtonElement>('[data-belt-stop]').forEach(b=>b.onclick=()=>void this.run(async()=>{const st=this.snapshot?.runtime.cell?.status;if(st==='Running'||st==='Paused')await request('/cell/stop','POST');return request('/instruments/'+b.dataset.beltStop+'/conveyor','POST',{speed:0});}));
  this.element.querySelectorAll<HTMLButtonElement>('[data-spawn]').forEach(b=>b.onclick=()=>void this.run(()=>request('/cell/spawn','POST',{conveyorId:b.dataset.spawn})));
  this.element.querySelectorAll<HTMLButtonElement>('[data-grip]').forEach(b=>b.onclick=()=>void this.run(()=>request('/instruments/'+b.dataset.grip+'/gripper','POST',{close:b.dataset.close==='1'})));
  this.element.querySelector<HTMLButtonElement>('#cell-start')!.onclick=()=>void this.run(()=>request('/cell/start','POST'));
  this.element.querySelector<HTMLButtonElement>('#cell-pause')!.onclick=()=>void this.run(()=>request('/cell/pause','POST'));
  this.element.querySelector<HTMLButtonElement>('#cell-resume')!.onclick=()=>void this.run(()=>request('/cell/resume','POST'));
  this.element.querySelector<HTMLButtonElement>('#cell-step')!.onclick=()=>void this.run(()=>request('/cell/step','POST'));
  this.element.querySelector<HTMLButtonElement>('#cell-stop')!.onclick=()=>void this.run(()=>request('/cell/stop','POST'));
  this.element.querySelector<HTMLButtonElement>('#cell-clear-fault')!.onclick=()=>void this.run(()=>request('/cell/clear-fault','POST'));
  this.element.querySelector<HTMLButtonElement>('#cell-clear-station')!.onclick=()=>void this.run(()=>request('/cell/clear-station','POST'));
  this.element.querySelector<HTMLButtonElement>('#cell-reset')!.onclick=()=>void this.run(()=>request('/cell/reset','POST'));
  const generate=(endpoint:string,extra?:Record<string,unknown>)=>void this.run(()=>{
    const value=(id:string)=>(this.element.querySelector('#cell-'+id) as HTMLInputElement).value;
    const points=Array.from(this.element.querySelectorAll<HTMLSelectElement>('[data-cell-point]')).map(p=>p.value);
    const maxCycles=Number((this.element.querySelector('#cell-max-cycles') as HTMLInputElement|null)?.value??f?.maxCycles??1);
    return request(endpoint,'POST',{expectedRevision:this.snapshot!.revision,robotId:value('robot'),conveyorId:value('conveyor'),sensorId:value('sensor'),gripperId:value('gripper'),cameraId:value('camera'),pointIds:points,speedPercent:Number(value('speed')),maxCycles,...extra});
  });
  this.element.querySelector<HTMLButtonElement>('#cell-generate')!.onclick=()=>generate('/cell/generate');
  this.element.querySelector<HTMLButtonElement>('#cell-generate-vision')!.onclick=()=>generate('/cell/generate-vision');
  this.element.querySelector<HTMLButtonElement>('#cell-generate-branch')!.onclick=()=>generate('/cell/generate-vision-branch');
  this.element.querySelector<HTMLButtonElement>('#cell-generate-pallet')!.onclick=()=>generate('/cell/generate-palletizing',{visionGuided:false,rows:2,cols:2,pitchX:56,pitchY:56,randomY:0,randomRz:0});
  this.element.querySelector<HTMLButtonElement>('#cell-generate-vsort')!.onclick=()=>generate('/cell/generate-palletizing',{visionGuided:true,rows:2,cols:2,pitchX:56,pitchY:56,randomY:22,randomRz:90});
  this.drawEditor();
 }
 private defaultStep(action:string,f:CellSequence):CellStep{
  const firstPoint=this.snapshot!.project.teachPoints[0]?.id??null;
  const label=f.steps.find(s=>s.label)?.label??'';
  switch(action){
   case 'Conveyor':return {name:'传送带速度',action,deviceId:f.conveyorId,pointId:null,value:80,timeout:30};
   case 'SpawnPart':return {name:'入口自动供料',action,deviceId:f.conveyorId,pointId:null,value:0,timeout:15};
   case 'Grip':return {name:'夹爪动作',action,deviceId:f.gripperId,pointId:null,value:0,timeout:30};
   case 'WaitSensor':return {name:'等待光电上升沿',action,deviceId:f.sensorId,pointId:null,value:0,timeout:60};
   case 'WaitIo':return {name:'等待光电清空',action,deviceId:f.sensorId,pointId:null,value:0,timeout:15};
   case 'WaitCapture':return {name:'等待相机曝光',action,deviceId:f.cameraId,pointId:null,value:0,timeout:15};
   case 'WaitVision':return {name:'等待视觉结果',action,deviceId:f.cameraId,pointId:null,value:0,timeout:15,targetLabel:label||null};
   case 'MoveTeach':return {name:'运动到示教点',action,deviceId:f.robotId,pointId:firstPoint,value:0,timeout:30};
   case 'MoveVision':return {name:'视觉引导运动',action,deviceId:f.robotId,pointId:firstPoint,value:0,timeout:30};
   case 'MoveStation':return {name:'工位码放运动',action,deviceId:f.robotId,pointId:firstPoint,value:0,timeout:30};
   case 'Jump':return {name:'跳转步骤',action,deviceId:null,pointId:null,value:0,timeout:10,targetLabel:label||null};
   default:return {name:'延时等待',action:'Delay',deviceId:null,pointId:null,value:1,timeout:10};
  }
 }
 private drawEditor(){
  const element=this.element.querySelector<HTMLElement>('#cell-editor')!,f=this.draft;if(!f){element.textContent='尚未生成流程。可点击工具栏“载入取放演示”。';return;}
  const option=(options:[string,string][],value:string|null)=>options.map(([id,name])=>'<option value="'+id+'" '+(id===value?'selected':'')+'>'+escape(name)+'</option>').join('');
  const dev=this.snapshot!.project.devices.map(d=>[d.id,d.name] as [string,string]),points=this.snapshot!.project.teachPoints.map(p=>[p.id,p.name] as [string,string]);
  element.innerHTML='<table class="cell-step-table"><thead><tr><th>标签</th><th>步骤名称</th><th>动作</th><th>设备 / 示教点</th><th>值</th><th>NG/跳转目标</th><th>超时 s</th><th>操作</th></tr></thead><tbody>'+f.steps.map((step,i)=>{
   const usesPoint=step.action==='MoveTeach'||step.action==='MoveVision'||step.action==='MoveStation';
   const noTarget=step.action==='Delay'||step.action==='Jump';
   const targetSelect=noTarget?'<span style="color:var(--muted)">—</span>':'<select data-config data-field="'+(usesPoint?'pointId':'deviceId')+'">'+option(usesPoint?points:dev,usesPoint?step.pointId:step.deviceId)+'</select>';
   return '<tr data-step="'+i+'"><td><input data-config data-field="label" placeholder="可选" value="'+escape(step.label??'')+'"></td><td><input data-config data-field="name" value="'+escape(step.name)+'"></td><td><select data-config data-field="action">'+option(Object.entries(actions),step.action)+'</select></td><td>'+targetSelect+'</td><td><input data-config data-field="value" type="number" step="any" value="'+step.value+'"></td><td><input data-config data-field="targetLabel" placeholder="标签" value="'+escape(step.targetLabel??'')+'"></td><td><input data-config data-field="timeout" type="number" min=".1" max="300" value="'+step.timeout+'"></td><td><div class="cell-step-ops"><button data-config class="btn outline" data-move-step="'+i+'" data-dir="-1" title="上移">↑</button><button data-config class="btn outline" data-move-step="'+i+'" data-dir="1" title="下移">↓</button><button data-config class="btn outline" data-delete-step="'+i+'">删</button></div></td></tr>';
  }).join('')+'</tbody></table><div class="cell-editor-bar"><label style="font-size:11px;color:var(--muted)">循环次数（0=无限） <input data-config id="cell-max-cycles" type="number" min="0" max="999" value="'+(f.maxCycles??1)+'" style="width:68px"></label><select data-config id="cell-new-action">'+option(Object.entries(actions),'Delay')+'</select><button id="cell-add-step" data-config class="btn outline">添加步骤</button><button id="cell-save-sequence" data-config class="btn primary">应用动作表</button></div>';
  element.querySelector<HTMLInputElement>('#cell-max-cycles')!.onchange=(e)=>{f.maxCycles=Number((e.target as HTMLInputElement).value);};
  element.querySelectorAll<HTMLInputElement|HTMLSelectElement>('[data-field]').forEach(input=>input.onchange=()=>{
   const index=Number(input.closest('[data-step]')?.getAttribute('data-step')),step=f.steps[index],field=input.dataset.field!;
   if(field==='value'||field==='timeout')step[field]=Number(input.value);
   else if(field==='label'||field==='targetLabel'){step[field]=input.value.trim()||null;}
   else if(field==='action'){const next=this.defaultStep(input.value,f);f.steps[index]={...next,name:step.name,label:step.label};this.drawEditor();}
   else (step as unknown as Record<string,unknown>)[field]=input.value;
  });
  element.querySelectorAll<HTMLButtonElement>('[data-move-step]').forEach(b=>b.onclick=()=>{
   const i=Number(b.dataset.moveStep),dir=Number(b.dataset.dir),j=i+dir;
   if(j<0||j>=f.steps.length)return;[f.steps[i],f.steps[j]]=[f.steps[j],f.steps[i]];this.drawEditor();
  });
  element.querySelectorAll<HTMLButtonElement>('[data-delete-step]').forEach(b=>b.onclick=()=>{f.steps.splice(Number(b.dataset.deleteStep),1);this.drawEditor();});
  element.querySelector<HTMLButtonElement>('#cell-add-step')!.onclick=()=>{
   const action=(element.querySelector('#cell-new-action') as HTMLSelectElement).value;
   f.steps.push(this.defaultStep(action,f));this.drawEditor();
  };
  element.querySelector<HTMLButtonElement>('#cell-save-sequence')!.onclick=()=>void this.run(()=>request('/cell/sequence','PUT',{expectedRevision:this.snapshot!.revision,sequence:f}));
 }
}
