; ---------------------------------------------------------------------------
;  gate.asm - "portail" execute par le thread de jeu de Ready or Not
;
;  L'application TOC envoie un message prive a la fenetre du jeu. Ce message
;  est traite par le thread principal d'Unreal (la pompe a messages tourne sur
;  le GameThread), ce qui permet d'appeler les UFunction du jeu au bon endroit,
;  sans DLL et sans patcher le code du jeu.
;
;  Page 0 (RX) : code      Page 1 (RW) : donnees
;  Assemblage : native\build-gate.ps1  ->  native\gate.bin
; ---------------------------------------------------------------------------

_TEXT SEGMENT ALIGN(16)

; ---- +0000h : procedure de fenetre ----------------------------------------
; rcx=hwnd  edx=msg  r8=wParam  r9=lParam
WndProc PROC
        cmp     edx, dword ptr [g_msg]
        jne     Forward
        cmp     r9, qword ptr [g_cookie]
        jne     Forward
        test    r8, r8
        jz      Forward
        jmp     RunBatch
Forward:
        sub     rsp, 38h
        mov     qword ptr [rsp+20h], r9
        mov     r9, r8
        mov     r8d, edx
        mov     rdx, rcx
        mov     rcx, qword ptr [g_origWndProc]
        call    qword ptr [g_CallWindowProcW]
        add     rsp, 38h
        ret
WndProc ENDP

; ---- execution d'un lot d'appels ProcessEvent -----------------------------
; r8 = lot   { u32 count; u32 state; u32 peOffset; u32 flagMask; u32 faults; ... ; entries @+20h }
; entree 30h { obj; class; func; params; item; u32 status; u32 _ }
RunBatch PROC
        push    rbx
        push    rbp
        push    rsi
        push    rdi
        push    r12
        push    r13
        push    r14
        push    r15
        sub     rsp, 0D8h
        movaps  xmmword ptr [rsp+30h], xmm6
        movaps  xmmword ptr [rsp+40h], xmm7
        movaps  xmmword ptr [rsp+50h], xmm8
        movaps  xmmword ptr [rsp+60h], xmm9
        movaps  xmmword ptr [rsp+70h], xmm10
        movaps  xmmword ptr [rsp+80h], xmm11
        movaps  xmmword ptr [rsp+90h], xmm12
        movaps  xmmword ptr [rsp+0A0h], xmm13
        movaps  xmmword ptr [rsp+0B0h], xmm14
        movaps  xmmword ptr [rsp+0C0h], xmm15

        ; reentrance : si un lot est deja en cours sur ce thread, on refuse
        cmp     dword ptr [g_active], 0
        jne     Busy
        cmp     dword ptr [r8+4], 0             ; deja execute (message en double)
        jne     Busy

        mov     dword ptr [r8+4], 1             ; state = running
        mov     qword ptr [rsp+20h], r8         ; lot
        lea     rax, [r8+20h]
        mov     qword ptr [rsp+28h], rax        ; entree courante
        mov     eax, dword ptr [r8]
        mov     dword ptr [rsp+0D0h], eax       ; restants

NextEntry:
        cmp     dword ptr [rsp+0D0h], 0
        jle     Done
        mov     rdi, qword ptr [rsp+28h]
        mov     rbx, qword ptr [rsp+20h]

        mov     rcx, qword ptr [rdi]            ; obj
        test    rcx, rcx
        jz      Stale
        mov     rax, qword ptr [rdi+20h]        ; FUObjectItem*
        test    rax, rax
        jz      Stale

        ; garde : toute violation d'acces a partir d'ici revient a Recover
        mov     qword ptr [g_savedRsp], rsp
        mov     edx, dword ptr gs:[48h]
        mov     dword ptr [g_guardTid], edx
        mov     dword ptr [g_active], 1

        cmp     qword ptr [rax], rcx            ; item->Object == obj ?
        jne     StaleGuarded
        mov     edx, dword ptr [rax+8]
        test    edx, dword ptr [rbx+0Ch]        ; Garbage / Unreachable ?
        jnz     StaleGuarded
        mov     rdx, qword ptr [rdi+8]
        cmp     qword ptr [rcx+10h], rdx        ; meme classe ?
        jne     StaleGuarded

        mov     rdx, qword ptr [rdi+10h]        ; UFunction*
        mov     r8,  qword ptr [rdi+18h]        ; params
        mov     rax, qword ptr [rcx]            ; vtable
        mov     r10d, dword ptr [rbx+8]         ; offset ProcessEvent
        call    qword ptr [rax+r10]

        mov     dword ptr [g_active], 0
        mov     rdi, qword ptr [rsp+28h]
        mov     dword ptr [rdi+28h], 1          ; ok
        jmp     Advance

StaleGuarded:
        mov     dword ptr [g_active], 0
Stale:
        mov     dword ptr [rdi+28h], 2          ; objet disparu
        jmp     Advance

Recover LABEL PTR
        ; on arrive ici depuis le VEH, rsp deja restaure
        mov     rdi, qword ptr [rsp+28h]
        mov     dword ptr [rdi+28h], 3          ; faute rattrapee
        mov     rbx, qword ptr [rsp+20h]
        inc     dword ptr [rbx+10h]

Advance:
        add     qword ptr [rsp+28h], 30h
        dec     dword ptr [rsp+0D0h]
        jmp     NextEntry

Done:
        mov     rbx, qword ptr [rsp+20h]
        mov     dword ptr [rbx+4], 2            ; state = done
        mov     eax, 1
        jmp     Epilogue
Busy:
        xor     eax, eax
Epilogue:
        movaps  xmm6,  xmmword ptr [rsp+30h]
        movaps  xmm7,  xmmword ptr [rsp+40h]
        movaps  xmm8,  xmmword ptr [rsp+50h]
        movaps  xmm9,  xmmword ptr [rsp+60h]
        movaps  xmm10, xmmword ptr [rsp+70h]
        movaps  xmm11, xmmword ptr [rsp+80h]
        movaps  xmm12, xmmword ptr [rsp+90h]
        movaps  xmm13, xmmword ptr [rsp+0A0h]
        movaps  xmm14, xmmword ptr [rsp+0B0h]
        movaps  xmm15, xmmword ptr [rsp+0C0h]
        add     rsp, 0D8h
        pop     r15
        pop     r14
        pop     r13
        pop     r12
        pop     rdi
        pop     rsi
        pop     rbp
        pop     rbx
        ret
RunBatch ENDP

; ---- filet de securite : gestionnaire d'exceptions vectorise --------------
; rcx = EXCEPTION_POINTERS*
        ALIGN 16
Veh PROC
        cmp     dword ptr [g_active], 0
        je      VehPass
        mov     rax, qword ptr [rcx]
        cmp     dword ptr [rax], 0C0000005h     ; ACCESS_VIOLATION
        je      VehCheck
        cmp     dword ptr [rax], 0C000001Dh     ; ILLEGAL_INSTRUCTION
        je      VehCheck
        cmp     dword ptr [rax], 0C0000094h     ; INT_DIVIDE_BY_ZERO
        jne     VehPass
VehCheck:
        mov     eax, dword ptr gs:[48h]
        cmp     eax, dword ptr [g_guardTid]
        jne     VehPass
        mov     rdx, qword ptr [rcx+8]          ; CONTEXT*
        lea     rax, Recover
        mov     qword ptr [rdx+0F8h], rax       ; Rip
        mov     rax, qword ptr [g_savedRsp]
        mov     qword ptr [rdx+98h], rax        ; Rsp
        mov     dword ptr [g_active], 0
        mov     eax, -1                         ; CONTINUE_EXECUTION
        ret
VehPass:
        xor     eax, eax                        ; CONTINUE_SEARCH
        ret
Veh ENDP

; ---- installation, executee une seule fois par un thread distant ----------
        ALIGN 16
Install PROC
        sub     rsp, 28h
        mov     ecx, 1
        lea     rdx, Veh
        call    qword ptr [g_AddVectoredExceptionHandler]
        mov     qword ptr [g_vehHandle], rax

        mov     rcx, qword ptr [g_hwnd]
        mov     edx, -4                         ; GWLP_WNDPROC
        call    qword ptr [g_GetWindowLongPtrW]
        test    rax, rax
        jz      InstallFail
        mov     qword ptr [g_origWndProc], rax

        mov     rcx, qword ptr [g_hwnd]
        mov     edx, -4
        lea     r8, WndProc
        call    qword ptr [g_SetWindowLongPtrW]
        test    rax, rax
        jz      InstallFail
        mov     dword ptr [g_installed], 1
        xor     eax, eax
        add     rsp, 28h
        ret
InstallFail:
        mov     eax, 1
        add     rsp, 28h
        ret
Install ENDP

; ---- table des points d'entree (lue par l'application) --------------------
        ALIGN 16
        ORG     0F00h
        DQ      034363145544147h                ; "GATE1C4" signature
        DD      WndProc - WndProc
        DD      Veh     - WndProc
        DD      Install - WndProc
        DD      0

; ---- page de donnees -------------------------------------------------------
        ORG     1000h
g_magic                         DQ 0            ; +000
g_hwnd                          DQ 0            ; +008
g_cookie                        DQ 0            ; +010
g_origWndProc                   DQ 0            ; +018
g_CallWindowProcW               DQ 0            ; +020
g_GetWindowLongPtrW             DQ 0            ; +028
g_SetWindowLongPtrW             DQ 0            ; +030
g_AddVectoredExceptionHandler   DQ 0            ; +038
g_vehHandle                     DQ 0            ; +040
g_savedRsp                      DQ 0            ; +048
g_msg                           DD 0            ; +050
g_active                        DD 0            ; +054
g_guardTid                      DD 0            ; +058
g_installed                     DD 0            ; +05C

_TEXT ENDS
END
