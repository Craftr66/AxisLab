import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { TransformControls } from 'three/addons/controls/TransformControls.js';
import type { Device, Pose, RuntimeSnapshot, CaptureWork } from './types';

THREE.Object3D.DEFAULT_UP.set(0, 0, 1);
const deg = Math.PI / 180;
const orange = new THREE.MeshStandardMaterial({ color: 0xe8a140, roughness: 0.38, metalness: 0.4 });
const metal = new THREE.MeshStandardMaterial({ color: 0x85929e, roughness: 0.4, metalness: 0.65 });
const dark = new THREE.MeshStandardMaterial({ color: 0x252e3a, roughness: 0.5, metalness: 0.45 });
const teal = new THREE.MeshStandardMaterial({ color: 0x48bcb7, roughness: 0.4, metalness: 0.4 });
const boxMaterial = new THREE.MeshStandardMaterial({ color: 0x8597c7, roughness: 0.5, metalness: 0.15 });
const workpieceBody = new THREE.MeshStandardMaterial({ color: 0xe6edf5, roughness: 0.42, metalness: 0.1 });
const workpieceTop = new THREE.MeshBasicMaterial({ color: 0xffffff, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 });
const workpieceMark = new THREE.MeshBasicMaterial({ color: 0x101820, polygonOffset: true, polygonOffsetFactor: -3, polygonOffsetUnits: -3 });
const lensMaterial = new THREE.MeshBasicMaterial({ color: 0x276581 });

function mesh(geometry: THREE.BufferGeometry, material: THREE.Material, position: number[]) {
  const object = new THREE.Mesh(geometry, material);
  object.position.set(...position as [number, number, number]);
  return object;
}
function cylinder(radius: number, length: number, position: number[], material: THREE.Material = dark) {
  const object = mesh(new THREE.CylinderGeometry(radius, radius, length, 32), material, position);
  object.rotation.x = Math.PI / 2;
  return object;
}
function frameLabel(text: string) {
  const canvas = document.createElement('canvas'); canvas.width = 96; canvas.height = 64;
  const context = canvas.getContext('2d')!;
  context.fillStyle = '#a5f4d7'; context.font = 'bold 42px Segoe UI'; context.textAlign = 'center';
  context.fillText(text, 48, 45);
  const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: new THREE.CanvasTexture(canvas), depthTest: false }));
  sprite.scale.set(42, 28, 1); sprite.position.set(0, 0, 94); return sprite;
}
function robotModel(device: Device, photo = false) {
  const group = new THREE.Group();
  const g = device.robot!.geometry;
  const diameters = [g.joint1Diameter, g.joint2Diameter, g.joint3Diameter, g.joint4Diameter, g.joint5Diameter, g.joint6Diameter];
  const plate = Math.min(30, g.baseHeight / 3);
  group.add(cylinder(diameters[0] * 1.05, plate, [0, 0, plate / 2]),
    cylinder(diameters[0] * 0.73, g.baseHeight - plate, [0, 0, (g.baseHeight + plate) / 2], orange));
  const count = device.robot!.jointPositions.length;
  const joints = Array.from({ length: count }, (_, i) => {
    const pivot = new THREE.Group(); pivot.matrixAutoUpdate = false;
    const radius = diameters[i] / 2;
    pivot.add(mesh(new THREE.SphereGeometry(radius, 24, 18), dark, [0, 0, 0]));
    const cap = cylinder(radius * 0.66, radius * 0.18, [0, -radius * 0.88, 0], metal);
    cap.rotation.x = 0; pivot.add(cap); group.add(pivot); return pivot;
  });
  const rods = Array.from({ length: count }, (_, i) => {
    const radius = Math.min(diameters[i], diameters[Math.min(i + 1, count - 1)]) * 0.38;
    const rod = new THREE.Mesh(new THREE.CylinderGeometry(radius, radius, 1, 24), orange);
    group.add(rod); return rod;
  });
  const flange = new THREE.Group(); flange.matrixAutoUpdate = false;
  flange.add(cylinder(diameters[count - 1] * 0.42, 15, [0, 0, 0], metal));
  if (!photo) flange.add(new THREE.AxesHelper(80), frameLabel('F'));
  const tool = new THREE.Group(); tool.matrixAutoUpdate = false;
  if (!photo) tool.add(new THREE.AxesHelper(75), mesh(new THREE.SphereGeometry(8, 12, 8), teal, [0, 0, 0]), frameLabel('T'));
  group.add(flange, tool);
  group.userData.visual = { joints, rods, flange, tool };
  return group;
}
function cameraModel(d: Device, photo = false, ownCamera = false) {
  const group = new THREE.Group();
  if (ownCamera) return group;
  group.add(mesh(new THREE.BoxGeometry(72, 55, 54), teal, [0, 0, -38]),
    cylinder(23, 30, [0, 0, -4]), cylinder(19, 3, [0, 0, 13], metal));
  group.add(cylinder(15, 4, [0, 0, 15], lensMaterial));
  if (photo) return group;
  const p = d.parameters;
  const z = 220;
  const corners = [[-p.cx / p.fx * z, -p.cy / p.fy * z, z],
    [(p.width - p.cx) / p.fx * z, -p.cy / p.fy * z, z],
    [(p.width - p.cx) / p.fx * z, (p.height - p.cy) / p.fy * z, z],
    [-p.cx / p.fx * z, (p.height - p.cy) / p.fy * z, z]];
  const lines: number[] = [];
  for (let i = 0; i < 4; i++) lines.push(0, 0, 18, ...corners[i], ...corners[i], ...corners[(i + 1) % 4]);
  const wire = new THREE.LineSegments(new THREE.BufferGeometry().setAttribute('position', new THREE.Float32BufferAttribute(lines, 3)),
    new THREE.LineBasicMaterial({ color: 0x4faaa8, transparent: true, opacity: 0.55 }));
  group.add(wire);
  return group;
}

function disposeGraph(root: THREE.Object3D) {
  root.traverse(object => {
    if (object.userData.calibrationMaterials) for (const material of object.userData.calibrationMaterials as THREE.Material[]) material.dispose();
    if (object instanceof THREE.Mesh || object instanceof THREE.Line) object.geometry.dispose();
    if (object instanceof THREE.Line) {
      const material = object.material;
      if (Array.isArray(material)) material.forEach(m => m.dispose()); else material.dispose();
    }
    if (object instanceof THREE.Sprite) { object.material.map?.dispose(); object.material.dispose(); }
  });
}
function industrialModel(d:Device,photo=false){
  const group=new THREE.Group(),p=d.parameters;
  if(d.typeId==='mechanism.conveyor'){
    group.add(mesh(new THREE.BoxGeometry(p.sizeX,p.sizeY,p.sizeZ),dark,[0,0,0]));
    group.add(mesh(new THREE.BoxGeometry(p.sizeX-12,p.sizeY-20,5),teal,[0,0,p.sizeZ/2+1]));
    for(const y of [-p.sizeY/2,p.sizeY/2])group.add(mesh(new THREE.BoxGeometry(p.sizeX,12,16),metal,[0,y,p.sizeZ/2]));
    for(let n=0;n<14;n++)group.add(mesh(new THREE.BoxGeometry(5,p.sizeY-24,2),dark,[(n/13-.5)*(p.sizeX-20),0,p.sizeZ/2+4]));
    const leg=Math.max(20,d.transform.z-p.sizeZ/2);
    for(const x of [-p.sizeX*.4,p.sizeX*.4])for(const y of [-p.sizeY*.35,p.sizeY*.35])group.add(mesh(new THREE.BoxGeometry(18,18,leg),metal,[x,y,-p.sizeZ/2-leg/2]));
  }else if(d.typeId==='tool.gripper'){
    group.add(mesh(new THREE.BoxGeometry(p.sizeX,p.sizeY*.8,p.sizeZ*.4),teal,[0,0,-p.sizeZ*.7]));
    const jaws=[-1,1].map(side=>mesh(new THREE.BoxGeometry(p.sizeX*.125,p.sizeY*.37,p.sizeZ*.8),metal,[side*p.sizeX*.525,0,-p.sizeZ/6]));
    group.add(...jaws);group.userData.gripJaws=jaws;group.userData.gripWidth=p.sizeX;
  }else if(d.typeId==='sensor.photoelectric'){
    for(const y of [-p.sizeY/2,p.sizeY/2])group.add(mesh(new THREE.BoxGeometry(22,22,30),orange,[0,y,0]));
    if(!photo){const beam=mesh(new THREE.BoxGeometry(2,p.sizeY,2),new THREE.MeshBasicMaterial({color:0x5ee0c0,transparent:true,opacity:.65}),[0,0,0]);group.add(beam);group.userData.sensorBeam=beam;}
  }else{
    // High-contrast vision workpiece: origin strictly at box center [0,0,0]
    group.add(mesh(new THREE.BoxGeometry(p.sizeX,p.sizeY,p.sizeZ),workpieceBody,[0,0,0]));
    const unit=Math.min(p.sizeX,p.sizeY);
    const zTop=p.sizeZ/2+0.12;
    const zMark=p.sizeZ/2+0.24;
    const border=Math.max(1.2,unit*0.075);
    // Crisp white top plate + 4 dark perimeter border strips for sharp edge extraction
    group.add(mesh(new THREE.PlaneGeometry(p.sizeX,p.sizeY),workpieceTop,[0,0,zTop]));
    group.add(
      mesh(new THREE.PlaneGeometry(p.sizeX,border),workpieceMark,[0,(p.sizeY-border)/2,zMark]),
      mesh(new THREE.PlaneGeometry(p.sizeX,border),workpieceMark,[0,-(p.sizeY-border)/2,zMark]),
      mesh(new THREE.PlaneGeometry(border,p.sizeY),workpieceMark,[(p.sizeX-border)/2,0,zMark]),
      mesh(new THREE.PlaneGeometry(border,p.sizeY),workpieceMark,[-(p.sizeX-border)/2,0,zMark]),
    );
    // Center datum circle
    group.add(mesh(new THREE.CircleGeometry(unit*0.14,32),workpieceMark,[0,0,zMark]));
    // Asymmetric +X directional pointer (triangle) + single-quadrant corner fiducial dot for unambiguous 0-360° angle
    const arrowShape=new THREE.Shape();
    arrowShape.moveTo(p.sizeX*0.36,0);
    arrowShape.lineTo(p.sizeX*0.18,unit*0.13);
    arrowShape.lineTo(p.sizeX*0.18,-unit*0.13);
    arrowShape.closePath();
    group.add(mesh(new THREE.ShapeGeometry(arrowShape),workpieceMark,[0,0,zMark]));
    group.add(mesh(new THREE.CircleGeometry(unit*0.065,24),workpieceMark,[p.sizeX*0.27,p.sizeY*0.26,zMark]));
    // Orange orientation strip on +X side wall for 3D visual clarity
    const stripH=Math.max(2,p.sizeZ*0.22);
    group.add(mesh(new THREE.BoxGeometry(0.4,p.sizeY*0.72,stripH),orange,[p.sizeX/2+0.15,0,0]));
  }
  return group;
}
function calibrationTarget(d: Device) {
  const group = new THREE.Group();
  const p = d.parameters;
  const white = new THREE.MeshBasicMaterial({ color: 0xffffff, side: THREE.DoubleSide });
  const black = new THREE.MeshBasicMaterial({ color: 0x000000, side: THREE.DoubleSide,
    polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2 });
  const base = mesh(new THREE.BoxGeometry(p.sizeX, p.sizeY, p.sizeZ), white, [0, 0, -p.sizeZ / 2]);
  group.add(base);
  const grid = d.typeId === 'vision.dotGrid';
  if (d.typeId === 'vision.orientedPart') {
    const unit = Math.min(p.sizeX, p.sizeY);
    group.add(mesh(new THREE.CircleGeometry(unit * .18, 96), black, [0, 0, 0]),
      mesh(new THREE.CircleGeometry(unit * .08, 96), black, [p.sizeX * .28, 0, 0]));
    group.userData.calibrationMaterials = [white, black];
    return group;
  }
  const radius = Math.min(p.sizeX, p.sizeY) * (grid ? 0.045 : 0.17);
  for (let row = 0; row < (grid ? 3 : 1); row++) for (let column = 0; column < (grid ? 3 : 1); column++) {
    group.add(mesh(new THREE.CircleGeometry(radius, 96), black,
      [grid ? (column - 1) * p.sizeX / 4 : 0, grid ? (row - 1) * p.sizeY / 4 : 0, 0]));
  }
  // Pattern coordinates lie in the device XY plane, with its origin at the centre.
  group.userData.calibrationMaterials = [white, black];
  return group;
}
function applyRuntime(root: THREE.Group, objects: Map<string, THREE.Group>, runtime: RuntimeSnapshot, photo = false) {
  for (const state of runtime.robots) {
    const object = objects.get(state.deviceId);
    if (!object || object.userData.poseId === state.poseId) continue;
    object.userData.poseId = state.poseId;
    const visual = object.userData.visual as { joints: THREE.Group[]; rods: THREE.Mesh[]; flange: THREE.Group; tool: THREE.Group };
    state.jointMatrices.forEach((matrix, index) => {
      visual.joints[index].matrix.fromArray(matrix); visual.joints[index].matrixWorldNeedsUpdate = true;
      const start = new THREE.Vector3().fromArray(matrix, 12);
      const end = new THREE.Vector3().fromArray(index < state.jointMatrices.length - 1 ? state.jointMatrices[index + 1] : state.flangeBase.matrix, 12);
      const delta = end.clone().sub(start);
      const rod = visual.rods[index]; rod.position.copy(start.clone().add(end).multiplyScalar(0.5));
      rod.scale.set(1, delta.length(), 1);
      rod.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), delta.normalize());
    });
    visual.flange.matrix.fromArray(state.flangeBase.matrix); visual.flange.matrixWorldNeedsUpdate = true;
    visual.tool.matrix.fromArray(state.tcpBase.matrix); visual.tool.matrixWorldNeedsUpdate = true;
  }
  for(const frame of runtime.devices){const object=objects.get(frame.deviceId);if(!object?.userData.pickable)continue;
    object.parent?.updateWorldMatrix(true,false);const matrix=new THREE.Matrix4().fromArray(frame.world.matrix);
    if(object.parent)matrix.premultiply(object.parent.matrixWorld.clone().invert());matrix.decompose(object.position,object.quaternion,object.scale);object.updateMatrixWorld(true);
  }
  // Sync dynamic runtime parts (spawned by feeder / placed on pallet)
  let dynGroup = root.children.find(c => c.userData.dynamicParts) as THREE.Group | undefined;
  const parts = runtime.parts ?? [];
  if (parts.length > 0 && !dynGroup) { dynGroup = new THREE.Group(); dynGroup.userData.dynamicParts = true; root.add(dynGroup); }
  if (dynGroup) {
    const liveIds = new Set(parts.map(p => p.id));
    for (const child of [...dynGroup.children]) {
      if (!liveIds.has(child.userData.partId)) { disposeGraph(child); dynGroup.remove(child); }
    }
    for (const p of parts) {
      let obj = dynGroup.children.find(c => c.userData.partId === p.id) as THREE.Group | undefined;
      if (!obj) {
        const stub: Device = { id: p.id, typeId: p.typeId, name: 'Part #' + p.serial, deviceNumber: p.serial, parentId: null, transform: p.world.pose, parameters: p.parameters, configurationRevision: 1, visible: true, attachmentFrameId: 'base', robot: null };
        obj = p.typeId.startsWith('vision.') ? calibrationTarget(stub) : industrialModel(stub, photo);
        obj.userData.partId = p.id; dynGroup.add(obj);
      }
      const m = new THREE.Matrix4().fromArray(p.world.matrix);
      m.decompose(obj.position, obj.quaternion, obj.scale);
      obj.updateMatrixWorld(true);
    }
  }
  // Render 3D pallet slot outlines in main viewport (not in camera capture)
  if (!photo) {
    const station = runtime.cell?.station;
    const prev = root.children.find(c => c.userData.stationOverlay) as THREE.Group | undefined;
    const key = station ? station.slots.map(s => `${s.index}:${s.partId ? 1 : 0}:${station.activeSlot === s.index ? 2 : 0}`).join('|') : '';
    if (!station) { if (prev) { disposeGraph(prev); root.remove(prev); } }
    else if (!prev || prev.userData.stationKey !== key) {
      if (prev) { disposeGraph(prev); root.remove(prev); }
      const overlay = new THREE.Group(); overlay.userData.stationOverlay = true; overlay.userData.stationKey = key;
      for (const s of station.slots) {
        const half = 22;
        const pts = [new THREE.Vector3(-half, -half, 0), new THREE.Vector3(half, -half, 0), new THREE.Vector3(half, half, 0), new THREE.Vector3(-half, half, 0), new THREE.Vector3(-half, -half, 0)];
        const color = s.partId ? 0x4fd1a5 : station.activeSlot === s.index ? 0xf0a848 : 0x56a8c8;
        const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints(pts), new THREE.LineBasicMaterial({ color }));
        line.position.set(s.targetPose.x, s.targetPose.y, Math.max(1, s.targetPose.z - 19.2));
        overlay.add(line);
      }
      root.add(overlay);
    }
  }
  for(const state of runtime.instruments??[]){const object=objects.get(state.deviceId);if(!object)continue;
    const jaws=object.userData.gripJaws as THREE.Mesh[]|undefined;jaws?.forEach((jaw,i)=>jaw.position.x=(i===0?-1:1)*Number(object.userData.gripWidth)*(state.closed ? .3125 : .525));
    const beam=object.userData.sensorBeam as THREE.Mesh|undefined;if(beam)(beam.material as THREE.MeshBasicMaterial).color.setHex(state.input?0xff6e6e:0x5ee0c0);
  }
}
function populateGraph(root: THREE.Group, objects: Map<string, THREE.Group>, devices: Device[], runtime?: RuntimeSnapshot, photoCameraId?: string) {
  for (const d of devices) {
    const object = d.robot ? robotModel(d, !!photoCameraId) : d.typeId === 'camera.pinhole' ? cameraModel(d, !!photoCameraId, d.id === photoCameraId) : d.typeId.startsWith('vision.') ? calibrationTarget(d) : ['mechanism.conveyor','tool.gripper','sensor.photoelectric','material.workpiece'].includes(d.typeId)?industrialModel(d,!!photoCameraId):
      new THREE.Group().add(new THREE.Mesh(new THREE.BoxGeometry(d.parameters.sizeX, d.parameters.sizeY, d.parameters.sizeZ), boxMaterial));
    object.userData.deviceId = d.id; object.visible = d.visible;
    object.userData.typeId=d.typeId;
    object.userData.pickable=d.typeId==='material.workpiece'||d.typeId==='vision.orientedPart';
    const t = d.transform;
    object.position.set(t.x, t.y, t.z); object.rotation.set(t.rx * deg, t.ry * deg, t.rz * deg, 'ZYX');
    objects.set(d.id, object);
  }
  for (const d of devices) {
    let parent = d.parentId ? objects.get(d.parentId)! : root;
    if (d.parentId && d.attachmentFrameId !== 'base') parent = d.attachmentFrameId === 'flange' ? parent.userData.visual.flange : parent.userData.visual.tool;
    parent.add(objects.get(d.id)!);
  }
  if (runtime) applyRuntime(root, objects, runtime, !!photoCameraId);
  root.updateMatrixWorld(true);
}

export class Viewport {
  private scene = new THREE.Scene();
  private camera = new THREE.PerspectiveCamera(42, 1, 1, 30000);
  private renderer: THREE.WebGLRenderer;
  private orbit: OrbitControls;
  private transform: TransformControls;
  private objects = new Map<string, THREE.Group>();
  private root = new THREE.Group();
  private grid: THREE.GridHelper;
  private selection: THREE.BoxHelper;
  private selected: string | null = null;
  private raycaster = new THREE.Raycaster();
  private pointerStart = [0, 0];
  private wasDragging = false;
  private frameCount = 0;
  private frameTime = performance.now();
  private workAxes = new THREE.AxesHelper(140);
  private trail = new THREE.Line(new THREE.BufferGeometry(), new THREE.LineBasicMaterial({color:0x69dfbb}));
  private trailPoints: THREE.Vector3[] = [];
  private trailSession = '';
  private trailRobot: string | null = null;

  constructor(private container: HTMLElement, private onSelect: (id: string | null) => void,
    private onTransform: (id: string, pose: Pose) => void) {
    this.renderer = new THREE.WebGLRenderer({ antialias: true, alpha: false });
    this.renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
    this.renderer.setClearColor(0x121a25);
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    container.prepend(this.renderer.domElement);
    this.scene.add(this.root, new THREE.HemisphereLight(0xddeaff, 0x354051, 2.3));
    const light = new THREE.DirectionalLight(0xfff4e2, 3.3); light.position.set(1000, -800, 1700); this.scene.add(light);
    const rim = new THREE.DirectionalLight(0x9ec5ff, 1.5); rim.position.set(-800, 600, 1000); this.scene.add(rim);
    this.grid = new THREE.GridHelper(6000, 60, 0x3c4d5c, 0x243240); this.grid.rotation.x = Math.PI / 2;
    this.scene.add(this.grid);
    this.workAxes.matrixAutoUpdate = false; this.workAxes.visible = false;
    this.workAxes.add(frameLabel('W'));
    this.scene.add(this.workAxes, this.trail);
    this.scene.add(new THREE.AxesHelper(200));
    this.orbit = new OrbitControls(this.camera, this.renderer.domElement);
    this.orbit.enableDamping = true; this.orbit.dampingFactor = 0.09;
    this.orbit.maxDistance = 10000; this.orbit.minDistance = 120;
    this.home();
    this.transform = new TransformControls(this.camera, this.renderer.domElement);
    this.transform.setSize(0.85); this.scene.add(this.transform.getHelper());
    this.transform.addEventListener('dragging-changed', event => {
      this.orbit.enabled = !event.value;
      if (event.value) this.wasDragging = true;
    });
    this.transform.addEventListener('mouseUp', () => {
      const object = this.selected ? this.objects.get(this.selected) : null;
      if (object && this.selected) {
        const angles = new THREE.Euler().setFromQuaternion(object.quaternion, 'ZYX');
        this.onTransform(this.selected, { x: object.position.x, y: object.position.y, z: object.position.z,
          rx: angles.x / deg, ry: angles.y / deg, rz: angles.z / deg });
      }
    });
    this.selection = new THREE.BoxHelper(new THREE.Object3D(), 0x5ce0c5); this.selection.visible = false;
    this.scene.add(this.selection);
    this.renderer.domElement.addEventListener('pointerdown', e => {
      this.pointerStart = [e.clientX, e.clientY]; this.wasDragging = false;
    });
    this.renderer.domElement.addEventListener('pointerup', e => {
      if (this.wasDragging || this.transform.axis || e.button !== 0 || Math.hypot(e.clientX - this.pointerStart[0], e.clientY - this.pointerStart[1]) > 4) return;
      const rect = this.renderer.domElement.getBoundingClientRect();
      this.raycaster.setFromCamera(new THREE.Vector2((e.clientX - rect.left) / rect.width * 2 - 1, -(e.clientY - rect.top) / rect.height * 2 + 1), this.camera);
      const hits = this.raycaster.intersectObjects([...this.objects.values()], true);
      const hit = hits.find(h => {
        for (let current: THREE.Object3D | null = h.object; current; current = current.parent) if (!current.visible) return false;
        return h.object instanceof THREE.Mesh;
      });
      let object: THREE.Object3D | null = hit?.object ?? null;
      while (object && !object.userData.deviceId) object = object.parent;
      this.onSelect(object?.userData.deviceId ?? null);
    });
    new ResizeObserver(() => this.resize()).observe(container);
    this.resize();
    this.renderer.setAnimationLoop(() => {
      this.orbit.update(); if (this.selection.visible) this.selection.update();
      this.renderer.render(this.scene, this.camera);
      this.frameCount++;
      const elapsed = performance.now() - this.frameTime;
      if (elapsed >= 1000) {
        const fps = document.querySelector('#fps'); if (fps) fps.textContent = `${Math.round(this.frameCount * 1000 / elapsed)} FPS`;
        this.frameCount = 0; this.frameTime = performance.now();
      }
    });
  }

  resize() {
    const { clientWidth: w, clientHeight: h } = this.container;
    this.renderer.setSize(w, h); this.camera.aspect = w / Math.max(h, 1); this.camera.updateProjectionMatrix();
  }
  home() { this.camera.position.set(1600, -1900, 1400); this.orbit.target.set(0, 0, 220); this.orbit.update(); }
  setMode(mode: 'translate' | 'rotate') { this.transform.setMode(mode); }
  toggleGrid() { this.grid.visible = !this.grid.visible; return this.grid.visible; }
  focus() {
    const selected = this.selected ? this.objects.get(this.selected) : null;
    if (!selected) { this.home(); return; }
    const bounds = new THREE.Box3().setFromObject(selected);
    const center = bounds.getCenter(new THREE.Vector3());
    const distance = Math.max(450, bounds.getSize(new THREE.Vector3()).length() * 1.7);
    this.camera.position.copy(center).add(new THREE.Vector3(1, -1.2, 0.8).normalize().multiplyScalar(distance));
    this.orbit.target.copy(center); this.orbit.update();
  }
  setDevices(devices: Device[], runtime?: RuntimeSnapshot) {
    this.transform.detach();
    disposeGraph(this.root);
    this.root.clear(); this.objects.clear();
    populateGraph(this.root, this.objects, devices, runtime);
    if (runtime) this.updateRuntime(runtime);
    this.scene.updateMatrixWorld(true);
    this.select(this.selected);
  }
  updateRuntime(runtime: RuntimeSnapshot) {
    applyRuntime(this.root, this.objects, runtime, false);
    this.scene.updateMatrixWorld(true);
    this.transform.enabled = !runtime.robots.some(r => r.status === 'Running' || r.controlOwnerId)&&runtime.cell?.status!=='Running'&&!runtime.instruments?.some(i=>i.running);
    const robot = runtime.robots.find(r=>r.deviceId === this.selected);
    this.workAxes.visible = !!robot;
    if (robot) this.workAxes.matrix.fromArray(robot.workWorld.matrix);
    if (this.trailSession !== runtime.sessionId || this.trailRobot !== (robot?.deviceId ?? null)) {
      this.trailPoints = []; this.trailSession = runtime.sessionId; this.trailRobot = robot?.deviceId ?? null;
    }
    if (robot) {
      const point = new THREE.Vector3().fromArray(robot.tcpWorld.matrix,12);
      if (!this.trailPoints.length || point.distanceTo(this.trailPoints.at(-1)!) > .5) {
        this.trailPoints.push(point); if(this.trailPoints.length>1500) this.trailPoints.shift();
      }
    }
    this.trail.geometry.dispose(); this.trail.geometry = new THREE.BufferGeometry().setFromPoints(this.trailPoints);
  }
  aimCamera(id: string): Pose {
    const object = this.objects.get(id)!;
    this.scene.updateMatrixWorld(true);
    const bounds = new THREE.Box3();
    for (const candidate of this.objects.values()) if (candidate !== object && candidate.userData.visual) bounds.expandByObject(candidate);
    const target = bounds.isEmpty() ? new THREE.Vector3(0, 0, 80) : bounds.getCenter(new THREE.Vector3());
    const position = object.getWorldPosition(new THREE.Vector3());
    if (position.distanceTo(target) < 1) throw new Error('相机与目标中心重合，请先移动相机。');
    const optical = new THREE.PerspectiveCamera(); optical.position.copy(position); optical.lookAt(target); optical.updateMatrixWorld(true);
    const world = optical.matrixWorld.clone().multiply(new THREE.Matrix4().makeScale(1, -1, -1));
    const local = object.parent!.matrixWorld.clone().invert().multiply(world);
    const angles = new THREE.Euler().setFromRotationMatrix(local, 'ZYX');
    const p = new THREE.Vector3().setFromMatrixPosition(local);
    return { x: p.x, y: p.y, z: p.z, rx: angles.x / deg, ry: angles.y / deg, rz: angles.z / deg };
  }
  focusCell(){
    const bounds=new THREE.Box3();for(const object of this.objects.values())if(object.userData.typeId!=='camera.pinhole')bounds.expandByObject(object);
    if(bounds.isEmpty())return;const target=bounds.getCenter(new THREE.Vector3()),size=bounds.getSize(new THREE.Vector3());
    const scale=Math.max(size.x,size.y,size.z,250);this.orbit.target.copy(target);this.camera.position.copy(target).add(new THREE.Vector3(1.05,-1.3,.85).multiplyScalar(scale));this.orbit.update();
  }
  async capture(work: CaptureWork): Promise<Blob> {
    if (this.renderer.getContext().isContextLost()) throw new Error('WebGL 上下文已失效，请重启界面。');
    const frozen = work.snapshot;
    const p = frozen.camera.parameters;
    const scene = new THREE.Scene(); scene.background = new THREE.Color(0x252e3a);
    const graph = new THREE.Group(); populateGraph(graph, new Map(), frozen.project.devices, frozen.runtime, frozen.camera.id);
    scene.add(graph, new THREE.HemisphereLight(0xddeaff, 0x354051, 2.3));
    const light = new THREE.DirectionalLight(0xfff4e2, 3.3); light.position.set(1000, -800, 1700); scene.add(light);
    const rim = new THREE.DirectionalLight(0x9ec5ff, 1.5); rim.position.set(-800, 600, 1000); scene.add(rim);
    const floorMaterial = new THREE.MeshStandardMaterial({ color: 0x323b47, roughness: 1 });
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(6000, 6000), floorMaterial); floor.position.z = -1; scene.add(floor);
    const camera = new THREE.PerspectiveCamera(); camera.matrixAutoUpdate = false;
    camera.matrix.fromArray(frozen.runtime.devices.find(d => d.deviceId === frozen.camera.id)!.world.matrix)
      .multiply(new THREE.Matrix4().makeScale(1, -1, -1));
    camera.projectionMatrix.makePerspective(-p.cx / p.fx, (p.width - p.cx) / p.fx, p.cy / p.fy, -(p.height - p.cy) / p.fy, 1, 30000);
    camera.projectionMatrixInverse.copy(camera.projectionMatrix).invert(); camera.updateMatrixWorld(true);
    const target = new THREE.WebGLRenderTarget(p.width, p.height, { samples: 4 }); target.texture.colorSpace = THREE.SRGBColorSpace;
    const previous = this.renderer.getRenderTarget();
    const pixels = new Uint8Array(p.width * p.height * 4);
    try {
      this.renderer.setRenderTarget(target); this.renderer.render(scene, camera);
      this.renderer.readRenderTargetPixels(target, 0, 0, p.width, p.height, pixels);
    } finally {
      this.renderer.setRenderTarget(previous); target.dispose(); disposeGraph(graph); floor.geometry.dispose(); floorMaterial.dispose();
    }
    const rgba = new Uint8ClampedArray(pixels.length);
    for (let y = 0; y < p.height; y++) rgba.set(pixels.subarray((p.height - 1 - y) * p.width * 4, (p.height - y) * p.width * 4), y * p.width * 4);
    const canvas = document.createElement('canvas'); canvas.width = p.width; canvas.height = p.height;
    canvas.getContext('2d')!.putImageData(new ImageData(rgba, p.width, p.height), 0, 0);
    return new Promise((resolve, reject) => canvas.toBlob(blob => blob ? resolve(blob) : reject(new Error('PNG 编码失败。')), 'image/png'));
  }
  select(id: string | null) {
    this.selected = id;
    const object = id ? this.objects.get(id) : null;
    this.selection.visible = !!object && object.visible;
    if (object) { this.selection.setFromObject(object); this.transform.attach(object); }
    else this.transform.detach();
  }
}
