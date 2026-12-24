namespace AnimeStudio.Shaders
{
    // in the order of d3d11TokenizedProgramFormat.h
    internal enum DxbcOpcode
    {
        Add, And, Break, BreakC, Call, CallC, Case, Continue, ContinueC, Cut, Default, DerivRtx, DerivRty, Discard, Div,
        Dp2, Dp3, Dp4, Else, Emit, EmitThenCut, EndIf, EndLoop, EndSwitch, Eq, Exp, Frc, FtoI, FtoU, Ge, IAdd, If, IEq,
        IGe, ILt, IMad, IMax, IMin, IMul, INe, INeg, IShl, IShr, ItoF, Label, Ld, LdMs, Log, Loop, Lt, Mad, Min, Max,
        CustomData, Mov, MovC, Mul, Ne, Nop, Not, Or, ResInfo, Ret, RetC, RoundNe, RoundNi, RoundPi, RoundZ, Rsq, Sample,
        SampleC, SampleCLz, SampleL, SampleD, SampleB, Sqrt, Switch, SinCos, UDiv, ULt, UGe, UMul, UMad, UMax, UMin, UShr,
        UtoF, Xor, DclResource, DclConstantBuffer, DclSampler, DclIndexRange, DclGsOutputTopology, DclGsInputPrimitive,
        DclMaxOutputVertexCount, DclInput, DclInputSgv, DclInputSiv, DclInputPs, DclInputPsSgv, DclInputPsSiv, DclOutput,
        DclOutputSgv, DclOutputSiv, DclTemps, DclIndexableTemp, DclGlobalFlags, Reserved0, Lod, Gather4, SamplePos,
        SampleInfo, Reserved1, HsDecls, HsControlPointPhase, HsForkPhase, HsJoinPhase, EmitStream, CutStream,
        EmitThenCutStream, InterfaceCall, BufInfo, DerivRtxCoarse, DerivRtxFine, DerivRtyCoarse, DerivRtyFine, Gather4C,
        Gather4Po, Gather4PoC, Rcp, F32ToF16, F16ToF32, UAddC, USubB, CountBits, FirstBitHi, FirstBitLo, FirstBitSHi, UBfe,
        IBfe, Bfi, BfRev, SwapC, DclStream, DclFunctionBody, DclFunctionTable, DclInterface, DclInputControlPointCount,
        DclOutputControlPointCount, DclTessDomain, DclTessPartitioning, DclTessOutputPrimitive, DclHsMaxTessFactor,
        DclHsForkPhaseInstanceCount, DclHsJoinPhaseInstanceCount, DclThreadGroup, DclUavTyped, DclUavRaw, DclUavStructured,
        DclTgsmRaw, DclTgsmStructured, DclResourceRaw, DclResourceStructured, LdUavTyped, StoreUavTyped, LdRaw, StoreRaw,
        LdStructured, StoreStructured, AtomicAnd, AtomicOr, AtomicXor, AtomicCmpStore, AtomicIAdd, AtomicIMax, AtomicIMin,
        AtomicUMax, AtomicUMin, ImmAtomicAlloc, ImmAtomicConsume, ImmAtomicIAdd, ImmAtomicAnd, ImmAtomicOr, ImmAtomicXor,
        ImmAtomicExch, ImmAtomicCmpExch, ImmAtomicIMax, ImmAtomicIMin, ImmAtomicUMax, ImmAtomicUMin, Sync, DAdd, DMax, DMin,
        DMul, DEq, DGe, DLt, DNe, DMov, DMovC, DtoF, FtoD, EvalSnapped, EvalSampleIndex, EvalCentroid, DclGsInstanceCount,
        Abort, DebugBreak, Reserved2, DDiv, DFma, DRcp, Msad, DtoI, DtoU, ItoD, UtoD
    }

    internal enum DxbcOperandType
    {
        Temp, Input, Output, IndexableTemp, Immediate32, Immediate64, Sampler, Resource, ConstantBuffer,
        ImmediateConstantBuffer, Label, InputPrimitiveId, OutputDepth, Null, Rasterizer, OutputCoverageMask, Stream,
        FunctionBody, FunctionTable, Interface, FunctionInput, FunctionOutput, OutputControlPointId, InputForkInstanceId,
        InputJoinInstanceId, InputControlPoint, OutputControlPoint, InputPatchConstant, InputDomainPoint, ThisPointer, Uav,
        ThreadGroupSharedMemory, InputThreadId, InputThreadGroupId, InputThreadIdInGroup, InputCoverageMask,
        InputThreadIdInGroupFlattened, InputGsInstanceId, OutputDepthGreaterEqual, OutputDepthLessEqual, CycleCounter
    }

    internal enum DxbcStage
    {
        Pixel, Vertex, Geometry, Hull, Domain, Compute
    }

    internal enum DxbcDimension
    {
        Unknown, Buffer, Texture1D, Texture2D, Texture2DMS, Texture3D, TextureCube, Texture1DArray, Texture2DArray,
        Texture2DMSArray, TextureCubeArray, RawBuffer, StructuredBuffer
    }
}
