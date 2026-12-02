#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <cstdint>
#include <math.h> 
#include "VMProtectSDK.h"

#define WM_WAKEUP_LUA (WM_USER + 1337)

WNDPROC oWndProc = NULL;
HWND hGameWindow = NULL;

// =======================
//   数据结构定义
// =======================
#pragma pack(push, 1) // 强制 1 字节对齐，防止 C# 和 C++ 之间出现内存错位
struct Vector3 {
    float x;
    float y;
    float z;
};

// 升级版的共享内存结构：支持多种指令分发
#pragma pack(push, 1)
struct SharedMemoryData {
    int securityToken;    // 动态安全令牌，必须放在最上面第一个！
    int commandType;      // 指令类型：0=空闲, 1=Move_To(CTM移动), 2=RightClick(Unit交互) 3=RightClick(GameObject交互), 4=AOE触发器, 5=LUA引擎执行通道, 6=法术指向目标封装
    DWORD myPlayerBase;   // 角色基址
    int ctmActionId;      // CTM 动作类型 (通常移动是 4)
    uint64_t targetGuid;  // 目标的 GUID (如果是移动到特定目标)
    Vector3 dest;         // 目标 XYZ 坐标
    DWORD targetBase;     // 目标对象的基址 (右键拾取/对话需要)
    int isCompleted;      // 状态：0=执行中, 1=已完成
    char luaPayload[10240];  //LUA引擎执行通道 支持10240字节大小的任何LUA代码(需要在客户端允许的范围内，比如插件代码等)
};
#pragma pack(pop)

HANDLE hMapFile = NULL;
SharedMemoryData* pSharedMem = nullptr;


// =======================
//   LUA引擎 函数封装
// =======================
typedef void(__fastcall* FrameScript_Execute_t)(const char* text, const char* name, int unused);
FrameScript_Execute_t WoW_DoString = (FrameScript_Execute_t)0x00704CD0;

// =======================
//   AOE 触发器函数封装
// =======================
typedef char(__fastcall* HandleTerrainClick_t)(Vector3* pCoords, void* edx_dummy);
HandleTerrainClick_t HandleTerrainClick = (HandleTerrainClick_t)0x006E60F0;
void DoGroundAOEAction(float targetX, float targetY, float targetZ) {
    // 把要砸的坐标，组装成底层的 Vector3 结构体
    Vector3 dest;
    dest.x = targetX;
    dest.y = targetY;
    dest.z = targetZ;
    HandleTerrainClick(&dest, nullptr);
}

// =======================
//   CTM 函数封装
// =======================
typedef char(__fastcall* ClickToMove_t)(DWORD playerPtr, DWORD edx_dummy, int actionId, uint64_t* pGuid, Vector3* pPos, float precision);
ClickToMove_t CTM_Call = (ClickToMove_t)0x00611130;
void DoCTMAction(DWORD myPlayer, int action, uint64_t targetGuid, Vector3 dest) {
    if (!myPlayer) return;

    // 必须用局部变量挂载，确保 a3 (*pGuid) 永远指向合法的内存，防止游戏解引用崩溃
    uint64_t guid_val = targetGuid;

    // 调用 0x00611130，底层逻辑闭环
    CTM_Call(myPlayer, 0, action, &guid_val, &dest, 2.0f);
}

// =======================
//   右键Unit 函数封装
// =======================
typedef void(__fastcall* OnRightClick_t)(DWORD pThis, DWORD edxDummy, int autoLoot);
OnRightClick_t RightClick_Call = (OnRightClick_t)0x0060BEA0;
void DoRightClickAction(DWORD targetBase) {
    if (!targetBase) return;
    // 传 1 代表强制开启 Shift 自动拾取
    RightClick_Call(targetBase, 0, 1);
}

// =======================
//   右键GameObject 函数封装
// =======================
typedef int(__fastcall* CGGameObject_OnRightClick_t)(DWORD pThis, DWORD edxDummy, int autoLoot);
CGGameObject_OnRightClick_t GameObject_RightClick = (CGGameObject_OnRightClick_t)0x005F8660;
void DoGameObjectRightClick(DWORD targetBase) {
    if (!targetBase) return;
    GameObject_RightClick(targetBase, 0, 1);
}

// =======================
//   法术指向目标封装
// =======================
typedef void(__fastcall* SpellTargetGuid_t)(uint64_t* pGuid, void* edx_dummy);
SpellTargetGuid_t SpellTargetGuid_Call = (SpellTargetGuid_t)0x006E5B10;
void DoSpellTargetGuidAction(uint64_t targetGuid) {
    if (targetGuid == 0) return;

    // 局部变量存 GUID，保证内存地址合法
    uint64_t guid_val = targetGuid;
    // 传入 &guid_val 给 ECX，传入 nullptr 给 EDX 占位！
    SpellTargetGuid_Call(&guid_val, nullptr);
}


// 多开窗口匹配器
BOOL CALLBACK EnumWindowsProc(HWND hwnd, LPARAM lParam) {
    DWORD dwProcId = 0;
    GetWindowThreadProcessId(hwnd, &dwProcId);
    if (dwProcId == (DWORD)lParam) {
        char className[256];
        GetClassNameA(hwnd, className, sizeof(className));
        if (strcmp(className, "GxWindowClassD3d") == 0) {
            hGameWindow = hwnd;
            return FALSE;
        }
    }
    return TRUE;
}

// 主线程安全执行
LRESULT CALLBACK hkWndProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam) {
    if (uMsg == WM_WAKEUP_LUA) {
        if (pSharedMem != nullptr) {

            // 核心拦截机制：核对“开门密码”
            // 如果 C# 传过来的 wParam 和共享内存里咱们自己生成的令牌对不上，直接视为攻击，拒绝执行！
            if (wParam != (WPARAM)pSharedMem->securityToken) {
                return 1; // 假装处理了消息，但直接无视它
            }

            // 密码核对成功，开始执行指令
            if (pSharedMem->commandType > 0) {
                __try 
                {
                    // 根据指令类型分发任务
                    switch (pSharedMem->commandType) 
                    {
                        case 1:
                        {   // Move_To CTM移动指令
                            DoCTMAction(pSharedMem->myPlayerBase, pSharedMem->ctmActionId, pSharedMem->targetGuid, pSharedMem->dest);
                            break;
                        }
                        case 2:
                        {  // RightClick 右键Unit交互指令  npc、怪物、尸体等
                            DoRightClickAction(pSharedMem->targetBase);
                            break;
                        }
                        case 3:
                        {    // RightClick 右键GameObject交互指令  非生物，比如草药、矿石、门等
                            DoGameObjectRightClick(pSharedMem->targetBase);
                            break;
                        }
                        case 4:
                        {  // AOE触发器指令
                            DoGroundAOEAction(pSharedMem->dest.x, pSharedMem->dest.y, pSharedMem->dest.z);
                            break;
                        }
                        case 5:
                        {
							// LUA引擎执行通道 (UTF-8 安全)
                            // 此时 pSharedMem->luaPayload 里面已经是 C# 准备好的纯正 UTF-8 字符串
                            WoW_DoString((const char*)pSharedMem->luaPayload, "Bot_DynamicLua", 0);
                            break;
                        }
                        case 6:
                        {
							// 法术指向目标封装 此项CALL功能稍特殊，比如施放 大型盐爆炸弹 对厄运之槌大门使用 ，需要厄运之槌大门的GUID 
                            DoSpellTargetGuidAction(pSharedMem->targetGuid);
                            break;
                        }
                        // 核心终极修复：统一通道清理 
                        // 不管执行了哪个 case，只要执行完了，立刻抹除指令，让 DLL 归于沉寂！
                        pSharedMem->commandType = 0;
                        pSharedMem->isCompleted = 1;
                    }
                }
                __except (EXCEPTION_EXECUTE_HANDLER) {
                    // 拦截异常，防止客户端崩溃
                }

                // 执行完毕，重置内存状态，但绝不重置令牌！
                pSharedMem->commandType = 0;
                pSharedMem->isCompleted = 1;
            }
        }
        return 1;
    }
    return CallWindowProc(oWndProc, hWnd, uMsg, wParam, lParam);
}

// 注入自启主线程
DWORD WINAPI MainThread(LPVOID lpReserved) {
    DWORD currentPid = GetCurrentProcessId();
    char memName[256];
    sprintf_s(memName, sizeof(memName), "WoW_Bot_SharedMem_%lu", currentPid);

    hMapFile = CreateFileMappingA(INVALID_HANDLE_VALUE, NULL, PAGE_READWRITE, 0, sizeof(SharedMemoryData), memName);
    if (hMapFile) {
        pSharedMem = (SharedMemoryData*)MapViewOfFile(hMapFile, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(SharedMemoryData));
        if (pSharedMem) {
            pSharedMem->securityToken = (int)GetTickCount64() ^ currentPid ^ 0x1337BEEF;
            pSharedMem->commandType = 0;
            pSharedMem->isCompleted = 0;
        }
    }

    EnumWindows(EnumWindowsProc, currentPid);

    if (hGameWindow) {
        oWndProc = (WNDPROC)SetWindowLongPtr(hGameWindow, GWLP_WNDPROC, (LONG_PTR)hkWndProc);
    }
    return TRUE;
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID lpReserved) {
    if (ul_reason_for_call == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hModule);
        CreateThread(nullptr, 0, MainThread, hModule, 0, nullptr);
    }
    return TRUE;
}
