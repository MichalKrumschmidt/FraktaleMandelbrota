OPTION CASEMAP:NONE

.const
ALIGN 16
LaneOffsets REAL8 0.0, 1.0, 2.0, 3.0
FourValue   REAL8 4.0
OneValue    REAL8 1.0
QuarterValue REAL8 0.25
CardioidTolerance REAL8 0.00000000000001
Period2SafeLimit REAL8 0.06249999999999

.CODE
PUBLIC MandelbrotAsm_RenderRow

; RCX points to:
;   0  int Width
;   4  int Height
;   8  int Row
;   12 int MaxIterations
;   16 double RealMinimum
;   24 double Scale
;   32 int* Iterations
;   40 double* MagnitudesSquared
;
; AVX2 evaluates four neighboring complex coordinates in parallel. The host
; C# wrapper verifies AVX2 support before making this entry point available.
MandelbrotAsm_RenderRow PROC
    sub     rsp, 168
    vmovdqu XMMWORD PTR [rsp + 0],   xmm6
    vmovdqu XMMWORD PTR [rsp + 16],  xmm7
    vmovdqu XMMWORD PTR [rsp + 32],  xmm8
    vmovdqu XMMWORD PTR [rsp + 48],  xmm9
    vmovdqu XMMWORD PTR [rsp + 64],  xmm10
    vmovdqu XMMWORD PTR [rsp + 80],  xmm11
    vmovdqu XMMWORD PTR [rsp + 96],  xmm12
    vmovdqu XMMWORD PTR [rsp + 112], xmm13
    vmovdqu XMMWORD PTR [rsp + 128], xmm14
    vmovdqu XMMWORD PTR [rsp + 144], xmm15

    mov     r8d, DWORD PTR [rcx]
    xor     r9d, r9d
    mov     r11, QWORD PTR [rcx + 32]
    mov     r10, QWORD PTR [rcx + 40]

    ; c_imaginary = (height / 2 - row) * scale
    mov     eax, DWORD PTR [rcx + 4]
    sar     eax, 1
    sub     eax, DWORD PTR [rcx + 8]
    cvtsi2sd xmm0, eax
    vmulsd  xmm0, xmm0, QWORD PTR [rcx + 24]
    vbroadcastsd ymm5, xmm0

    vbroadcastsd ymm2, QWORD PTR [rcx + 24]
    vmovupd ymm3, YMMWORD PTR [LaneOffsets]
    vbroadcastsd ymm10, QWORD PTR [FourValue]
    vbroadcastsd ymm15, QWORD PTR [OneValue]
    cvtsi2sd xmm0, DWORD PTR [rcx + 12]
    vbroadcastsd ymm11, xmm0

RenderNextVector:
    ; c_real = real_minimum + (column + lane) * scale
    vmulpd  ymm0, ymm3, ymm2
    mov     eax, r9d
    cvtsi2sd xmm1, eax
    vmulsd  xmm1, xmm1, QWORD PTR [rcx + 24]
    vaddsd  xmm1, xmm1, QWORD PTR [rcx + 16]
    vbroadcastsd ymm4, xmm1
    vaddpd  ymm4, ymm4, ymm0
    vmulpd  ymm1, ymm5, ymm5       ; c_imaginary squared (used by the interior tests)
    vmulpd  ymm0, ymm4, ymm4
    vaddpd  ymm0, ymm0, ymm1        ; |c| squared: points outside radius 2 escape after one iteration
    vcmpltpd ymm13, ymm10, ymm0     ; 4.0 < |c| squared

    vxorpd  ymm6, ymm6, ymm6        ; z_real
    vxorpd  ymm7, ymm7, ymm7        ; z_imaginary
    vxorpd  ymm8, ymm8, ymm8        ; iteration counts
    vblendvpd ymm8, ymm8, ymm15, ymm13 ; start those lanes at one iteration
    vxorpd  ymm9, ymm9, ymm9        ; |z| squared
    vblendvpd ymm9, ymm9, ymm0, ymm13 ; their first |z| squared is |c| squared

    ; Skip points in the main cardioid and period-2 bulb. The limits are
    ; conservatively shrunken to avoid classifying a rounded boundary point as interior.
    vsubpd  ymm0, ymm4, QWORD PTR [QuarterValue]
    vmulpd  ymm13, ymm0, ymm0
    vaddpd  ymm13, ymm13, ymm1
    vaddpd  ymm0, ymm0, ymm13
    vmulpd  ymm0, ymm0, ymm13
    vbroadcastsd ymm12, QWORD PTR [QuarterValue]
    vmulpd  ymm12, ymm12, ymm1
    vbroadcastsd ymm13, QWORD PTR [CardioidTolerance]
    vsubpd  ymm12, ymm12, ymm13
    vcmplepd ymm12, ymm0, ymm12  ; main cardioid mask

    vaddpd  ymm0, ymm4, ymm15
    vmulpd  ymm0, ymm0, ymm0
    vaddpd  ymm0, ymm0, ymm1
    vbroadcastsd ymm13, QWORD PTR [Period2SafeLimit]
    vcmplepd ymm0, ymm0, ymm13   ; period-2 bulb mask
    vpor    ymm12, ymm12, ymm0
    vblendvpd ymm8, ymm8, ymm11, ymm12 ; known interior lanes start at the iteration limit

EscapeLoop:
    vcmplepd ymm12, ymm9, ymm10
    vcmpltpd ymm13, ymm8, ymm11
    vandpd   ymm12, ymm12, ymm13
    vptest   ymm12, ymm12
    jz       StoreVector

    vmulpd  ymm14, ymm6, ymm6       ; z_real squared
    vmulpd  ymm13, ymm7, ymm7       ; z_imaginary squared
    vmulpd  ymm0, ymm6, ymm7
    vaddpd  ymm0, ymm0, ymm0
    vaddpd  ymm0, ymm0, ymm5        ; next z_imaginary
    vsubpd  ymm14, ymm14, ymm13
    vaddpd  ymm14, ymm14, ymm4      ; next z_real
    vblendvpd ymm6, ymm6, ymm14, ymm12
    vblendvpd ymm7, ymm7, ymm0, ymm12

    vandpd  ymm13, ymm12, ymm15
    vaddpd  ymm8, ymm8, ymm13
    vmulpd  ymm14, ymm6, ymm6
    vmulpd  ymm13, ymm7, ymm7
    vaddpd  ymm9, ymm14, ymm13
    jmp     EscapeLoop

StoreVector:
    vcvttpd2dq xmm0, ymm8
    vmovdqu XMMWORD PTR [r11], xmm0
    vmovupd YMMWORD PTR [r10], ymm9
    add     r11, 16
    add     r10, 32
    add     r9d, 4
    cmp     r9d, r8d
    jl      RenderNextVector

    vmovdqu xmm6,  XMMWORD PTR [rsp + 0]
    vmovdqu xmm7,  XMMWORD PTR [rsp + 16]
    vmovdqu xmm8,  XMMWORD PTR [rsp + 32]
    vmovdqu xmm9,  XMMWORD PTR [rsp + 48]
    vmovdqu xmm10, XMMWORD PTR [rsp + 64]
    vmovdqu xmm11, XMMWORD PTR [rsp + 80]
    vmovdqu xmm12, XMMWORD PTR [rsp + 96]
    vmovdqu xmm13, XMMWORD PTR [rsp + 112]
    vmovdqu xmm14, XMMWORD PTR [rsp + 128]
    vmovdqu xmm15, XMMWORD PTR [rsp + 144]
    add     rsp, 168
    vzeroupper
    ret
MandelbrotAsm_RenderRow ENDP

END
