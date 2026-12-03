namespace AxisLab.Core;

public record ConveyorSettings(double Speed = 80);
public record GripperSettings(double GraspRange = 15);
public record PhotoelectricSettings(Guid? CameraId = null, Guid? StopConveyorId = null, bool Enabled = true);
public record FeederSettings(double RandomY = 0, double RandomRz = 0, double MinGap = 20);
public record PalletStation(int Rows = 2, int Cols = 2, double PitchX = 56, double PitchY = 56);
public record CellStep(string Name, string Action, Guid? DeviceId = null, Guid? PointId = null,
    double Value = 0, double Timeout = 30, string? Label = null, string? TargetLabel = null);
public record CellSequence(Guid Id, string Name, Guid RobotId, Guid ConveyorId, Guid SensorId,
    Guid GripperId, Guid CameraId, CellStep[] Steps, double SpeedPercent = 35, int MaxCycles = 1,
    FeederSettings? Feeder = null, PalletStation? Station = null);
public record VisionResult(uint RequestId, long TriggerSequence, bool Ok, double X, double Y, double Rz,
    string Frame = "base");
public record VisionHandshakeState(string Status, uint RequestId, long TriggerSequence, Guid? FrameId,
    string? ErrorCode, string? Message, VisionResult? Result);
public record RuntimePartState(Guid Id, int Serial, string TypeId, DeviceParameters Parameters,
    CoordinateFrame World, string State, int? SlotIndex = null);
public record StationSlotState(int Index, int Row, int Col, Guid? PartId, int? PartSerial, Pose TargetPose);
public record StationRuntimeState(int Rows, int Cols, int Occupied, int Total, int? ActiveSlot,
    StationSlotState[] Slots);
public record CellRunState(string Status, int StepIndex, int StepCount, string Message, string? ErrorCode,
    double Elapsed, Guid? HeldPartId, VisionHandshakeState? Vision = null,
    int CycleCount = 0, int MaxCycles = 1, int OkCount = 0, int NgCount = 0,
    bool StepMode = false, bool PauseRequested = false,
    StationRuntimeState? Station = null, int SpawnedCount = 0, int ActivePartsOnBelt = 0, double PartsPerMinute = 0);
public record IndustrialState(Guid DeviceId, bool Running, bool Input, bool Closed, Guid? PartId,
    uint RisingEdges, double Speed);
public record CameraTriggerEvent(long Sequence, Guid SensorId, Guid CameraId, Guid SessionId,
    Guid? CaptureId = null, Guid? FrameId = null, string Status = "Pending", string? Error = null);
