using System.Buffers.Binary;
using System.Globalization;

namespace AxisLab.Core;

public sealed class ModbusException(byte code) : Exception { public byte Code { get; } = code; }
public static class ModbusProtocol
{
    public const int RegisterCount = 234;
    public const int SelectDevice = 200, DiscoveryPage = 201, BankStart = 202, Heartbeat = 230, Submit = 232;
    public static ushort TypeCode(Device d) => d.TypeId switch { "robot.generic6r" => 1, "robot.generic3r" => 2, "camera.pinhole" => 10, "vision.dotTarget" => 21, "vision.dotGrid" => 22, "vision.orientedPart" => 23,"mechanism.conveyor"=>30,"tool.gripper"=>31,"sensor.photoelectric"=>32,"material.workpiece"=>33, _ => 20 };
    public static ushort Capabilities(Device d) => d.Robot is not null ? (ushort)927 : d.TypeId == "camera.pinhole" ? (ushort)97 : d.Photoelectric is not null?(ushort)1025:d.Conveyor is not null||d.Gripper is not null?(ushort)2049:(ushort)1;
    public static ulong SessionToken(Guid id) => ulong.Parse(id.ToString("N")[..16], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    public static uint U32(ushort[] a, int i) => ((uint)a[i] << 16) | a[i + 1];
    public static ulong U64(ushort[] a, int i) => ((ulong)U32(a, i) << 32) | U32(a, i + 2);
    public static double Float(ushort[] a, int i) => BitConverter.Int32BitsToSingle(unchecked((int)U32(a, i)));
    public static void Put32(ushort[] a, int i, uint value) { a[i] = (ushort)(value >> 16); a[i + 1] = (ushort)value; }
    public static void Put64(ushort[] a, int i, ulong value) { Put32(a, i, (uint)(value >> 32)); Put32(a, i + 2, (uint)value); }
    public static void PutFloat(ushort[] a, int i, double value) => Put32(a, i, unchecked((uint)BitConverter.SingleToInt32Bits((float)value)));
    public static byte[] Words(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), values[i]);
        return bytes;
    }
    public static readonly Dictionary<string, ushort> Errors = new()
    {
        ["None"] = 0, ["NoDevice"] = 1, ["SessionChanged"] = 2, ["ConfigurationChanged"] = 3,
        ["InvalidSequence"] = 4, ["SequenceConflict"] = 5, ["SequenceTooOld"] = 6,
        ["UnsupportedCommand"] = 7, ["InvalidParameters"] = 8, ["NotRobot"] = 9, ["NotCamera"] = 10,
        ["ControlBusy"] = 11, ["NoControl"] = 12, ["RobotBusy"] = 13, ["JointLimit"] = 14,
        ["InvalidJoints"] = 15, ["InvalidSpeed"] = 16, ["RendererUnavailable"] = 17,
        ["CameraBusy"] = 18, ["CaptureQueueFull"] = 19, ["CaptureTimeout"] = 20,
        ["RendererDisconnected"] = 21, ["SceneChanged"] = 22, ["CaptureCancelled"] = 23,
        ["MotionTooLong"] = 24, ["DeviceNotFound"] = 25, ["CaptureTooLarge"] = 26,
        ["RenderFailed"] = 27, ["InvalidPng"] = 28, ["CaptureNotFound"] = 29,
        ["IkUnreachable"] = 30, ["CollisionDetected"] = 31, ["SingularPath"] = 32, ["PlanningLimit"] = 33,
        ["StaleTeachPoint"] = 34, ["TeachPointNotFound"] = 35, ["InvalidPose"] = 36, ["InvalidFrame"] = 37,
        ["UnsupportedPose"] = 38, ["MountedRobotUnsupported"] = 39,["CellActive"]=41,["InvalidInstrument"]=42,["InvalidCellSequence"]=43,["CellTimeout"]=44,["GripEmpty"]=45,["CellCancelled"]=46,
        ["VisionNotWaiting"]=47,["VisionStaleRequest"]=48,["VisionFrameMismatch"]=49,["VisionDuplicateResult"]=50,["VisionNg"]=51,["VisionTimeout"]=52,["InvalidVisionResult"]=53,["VisionNoExposure"]=54,
        ["CellFaulted"]=55,["CellNotRunning"]=56,["CellNotPaused"]=57,["CellLoopLimit"]=58,["StationFull"]=59,["FeederBlocked"]=60, ["InternalError"] = 255
    };
    public static ushort Error(string? code) => code is null ? (ushort)0 : Errors.GetValueOrDefault(code, (ushort)255);
    public static object Describe() => new
    {
        protocol = "AxisLab Modbus TCP v1", version = 1, unitId = 1, defaultPort = 1502,
        addressMode = "zero-based PDU", byteOrder = "big-endian", wordOrder = "high-word-first ABCD",
        functions = new[] { 3, 6, 16 }, heartbeatMilliseconds = 5000,
        extension = 5, commands = new { acquire = 1, release = 2, moveJ = 3, stop = 4, capture = 5, cancelCapture = 6, movePose = 7, moveL = 8, teachPoint = 9,setConveyor=10,setGripper=11,startCell=12,stopCell=13,submitVisionResult=14,pauseCell=15,resumeCell=16,stepCell=17,clearCellFault=18 },
        states = new { idle = 0, accepted = 1, running = 2, completed = 3, failed = 4, cancelled = 5, rejected = 6 },
        deviceTypes = new { robot6r = 1, robot3r = 2, camera = 10, box = 20, dotTarget = 21, dotGrid = 22, orientedPart = 23,conveyor=30,gripper=31,photoelectric=32,workpiece=33 },
        errors = Errors,
        instrumentRegisters = new[] {
            new { address=108,count=1,access="R",name="Selected instrument flags:bit0 belt running,bit1 photoelectric input,bit2 gripper closed,bit3 associated part" },
            new { address=110,count=2,access="R",name="Photoelectric rising edge count UInt32" },
            new { address=112,count=2,access="R",name="Conveyor speed mm/s Float32" },
            new { address=114,count=1,access="R",name="Associated workpiece device number,0 none" } },
        registers = new object[] {
            new { address=0, count=1, access="R", name="Magic 0x4158" }, new { address=1, count=1, access="R", name="Protocol version 1" },
            new { address=2, count=1, access="R", name="Application 0x0204" }, new { address=3, count=1, access="R", name="Modbus listening flag" },
            new { address=4, count=4, access="R", name="Project session token UInt64" }, new { address=8, count=2, access="R", name="Read snapshot sequence UInt32" },
            new { address=10, count=1, access="R", name="Device count" }, new { address=11, count=1, access="R", name="Selected device number" },
            new { address=12, count=1, access="R", name="Device type" }, new { address=13, count=1, access="R", name="Axis count" },
            new { address=14, count=1, access="R", name="Control: 0 free, 1 this connection, 2 other connection" },
            new { address=15, count=1, access="R", name="Latest submitted command state" }, new { address=16, count=1, access="R", name="Business error code" },
            new { address=17, count=1, access="R", name="Selected device capabilities bitmask" },
            new { address=18, count=2, access="R", name="Latest submitted sequence UInt32" }, new { address=20, count=2, access="R", name="Latest accepted sequence UInt32" },
            new { address=22, count=2, access="R", name="Latest terminal sequence UInt32" }, new { address=24, count=2, access="R", name="Result frame token UInt32" },
            new { address=26, count=2, access="R", name="Connection client ID UInt32" }, new { address=28, count=1, access="R", name="Heartbeat timeout seconds" },
            new { address=29, count=1, access="R", name="Selected identity is valid in current project: 0/1" }, new { address=30, count=1, access="R", name="Actual Modbus port" },
            new { address=31, count=1, access="R", name="Actual HTTP port" }, new { address=32, count=12, access="R", name="J1..J6 Float32; unused axes zero" },
            new { address=44, count=12, access="R", name="TCP base XYZRxRyRz Float32" }, new { address=56, count=12, access="R", name="Flange base XYZRxRyRz Float32" },
            new { address=68, count=12, access="R", name="TCP world XYZRxRyRz Float32" }, new { address=80, count=12, access="R", name="Device world XYZRxRyRz Float32" },
            new { address=92, count=4, access="R", name="PoseId UInt64" }, new { address=96, count=1, access="R", name="Motion 0 idle,1 running,2 completed,3 cancelled,4 failed" },
            new { address=97, count=1, access="R", name="Motion progress 0..1000" }, new { address=98, count=2, access="R", name="Configuration revision UInt32" },
            new { address=100, count=8, access="R", name="Device UUID, 32 hex chars in eight UInt16 words" },
            new { address=108, count=8, access="R", name="Camera fx/fy/cx/cy Float32" }, new { address=116, count=2, access="R", name="Camera width/height UInt16" },
            new { address=118, count=1, access="R", name="Control heartbeat remaining milliseconds" },
            new { address=119, count=1, access="R", name="Current step 1-based" }, new { address=120, count=1, access="R", name="Total steps" },
            new { address=121, count=1, access="R", name="Motion kind 0 idle,1 MoveJ,2 MoveL" }, new { address=122, count=1, access="R", name="Motion error" },
            new { address=123, count=1, access="R", name="v1 extension level 5" }, new { address=124, count=4, access="R", name="Cell status 0idle/1running/2completed/3cancelled/4failed/5paused,step,total,error" },
            new { address=128, count=64, access="R", name="Discovery page: 16 rows of number/type/axes/capabilities" },
            new { address=192, count=2, access="R", name="Vision request ID UInt32 (0=idle)" }, new { address=194, count=2, access="R", name="Vision trigger sequence UInt32" },
            new { address=196, count=1, access="R", name="Vision status 0idle/1waiting/2ok/3ng/4timeout/5rejected" }, new { address=197, count=1, access="R", name="Vision error code" },
            new { address=198, count=1, access="R", name="Cell completed cycle count UInt16" }, new { address=199, count=1, access="R", name="Cell OK count (low byte) and NG count (high byte)" },
            new { address=200, count=1, access="RW", name="Select stable device number; FC06 or FC16(count=1)" }, new { address=201, count=1, access="RW", name="Discovery page zero-based; FC06 or FC16(count=1)" },
            new { address=202, count=1, access="RW", name="Staged opcode" }, new { address=203, count=1, access="RW", name="Opcode7/8: bit0 position-only, bits1..2 frame 0base/1world/2work; other opcodes zero" },
            new { address=204, count=1, access="RW", name="Target joint count 3 or 6 for MoveJ" }, new { address=205, count=1, access="RW", name="Reserved zero" },
            new { address=206, count=12, access="RW", name="Opcode3:J1..J6;7/8:XYZRxRyRz;10:first Float32 conveyor mm/s,0stop;11:first Float32 0open/1close" }, new { address=218, count=2, access="RW", name="Speed percent Float32" },
            new { address=220, count=4, access="RW", name="Expected project session UInt64" }, new { address=224, count=2, access="RW", name="Expected configuration revision UInt32" },
            new { address=226, count=1, access="RW", name="Opcode9 teach point number; otherwise zero" }, new { address=227, count=3, access="RW", name="Reserved zero" }, new { address=230, count=2, access="RW", name="Heartbeat UInt32; FC16 exact pair, must change" },
            new { address=232, count=2, access="W", name="Submit sequence UInt32; FC16 exact pair, write last" }
        }
    };
}
