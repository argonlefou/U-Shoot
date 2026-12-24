using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UsCore.Config;
using UsCore.Launcher;
using UsCore.Logging;
using UsCore.MameOutput;
using UsCore.Memory;
using UsCore.VirtualControllers;

namespace U_Shoot.Games
{
    public class Game_TtxBlockKingBallShooter : BaseGame32
    {
        protected override bool PATCH_PEB_DEBUG_FLAG { get { return false; } }

        private const string JCONFIGDLL_NAME = "JVSEmuBC.dll";
        private UInt32 _JConfigDll_BaseAddress;

        #region LOADER MEMORY ADDRESSES                
        private UInt32 _ResolutionWidth_Patch_Offset = 0x0026CEF6;
        private UInt32 _ResolutionHeight_Patch_Offset = 0x0026CEFD;
        private InjectionStruct32 _WindowedMode_InjectionStruct = new InjectionStruct32(0x0026CEEE, 6);
        private InjectionStruct32 _NoCursor_InjectionStruct = new InjectionStruct32(0x00031280, 5);
        #endregion

        #region INPUTS MEMORY ADDRESSES   
        private UInt32 _Buttons_Offset = 0x00546A20;
        private UInt32 _AxisX_Offset = 0x005473D0;
        private UInt32 _AxisY_Offset = 0x005473D4;
        private UInt32 _ScreenTouched_Offset = 0x00546A19;
        private UInt32 _CoinsIn_Ptr_Offset = 0x005469B0;
        private UInt32 _LoadLibraryA_Ptr_Offset = 0x0027E294;
        private UInt32 _InitialCall_Offset = 0x000DA48E;
        private UInt32 _JConfig_SettingsBuffer_Offset = 0x0004C1F0;
        private UInt32 _JConfig_InputsBuffer_Offset = 0x0004C324;
        private NopStruct32 _Nop_AxisX = new NopStruct32(0x002597FF, 6);
        private NopStruct32 _Nop_AxisY = new NopStruct32(0x002597E9, 5);
        private NopStruct32 _Nop_BtnTriggerReset = new NopStruct32(0x00259852, 6);
        private NopStruct32 _Nop_Buttons = new NopStruct32(0x0024AD85, 6);
        //private NopStruct32 _Nop_BtnTrigger = new NopStruct32(0x06368C806, 4);
        private InjectionStruct32 _BootLoader_InjectionStruct = new InjectionStruct32(0x000CFE84, 5);
        private BreakpointStruct32 _JConfigUnpacked_Breakpointstruct = new BreakpointStruct32(0x0005878D, 5);
        private InjectionStruct32 _JconfigSettings_InjectionStruct = new InjectionStruct32(0x00001424, 5);
        private InjectionStruct32 _JconfigInputs_InjectionStruct = new InjectionStruct32(0x00009EE4, 5);        

        //Custom Data
        private UInt32 _JConfigDll_Path_CaveAddress;
        private UInt32 _JConfigSettingsData_CaveAddress;
        private UInt32 _JConfigInputsData_CaveAddress;
        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _Credits_Ptr_Offset = 0x005469E0;
        private UInt32 _Lamps_Offset = 0x00546B42;
        private InjectionStruct32 _OutputDamage_InjectionStruct = new InjectionStruct32(0x00241490, 7);

        //Custom Data
        private UInt32 _CtmDamage_CaveAddress;
        #endregion

        //Default game resolution is 1024x768
        private int _ResolutionWidth = 1024;
        private int _ResolutionHeight = 768;

        public Game_TtxBlockKingBallShooter(GameConfig Config) : base(Config)
        {
            _KnownMd5Prints.Add("Block King Ball Shooter v1.05 - Original encrypted", "42b7ab17909d13ff096f2b08ece6bf2a");
            _KnownMd5Prints.Add("Block King Ball Shooter v1.05 - Original unpacked", "f6a075f6a4ea2c4879203d27e646b2be");
            _KnownMd5Prints.Add("Block King Ball Shooter v1.05 - For JConfig", "7e2fae81627c05a836033918e01046c6");

            if (_GameConfig.ResolutionWidth > 0)
                _ResolutionWidth = _GameConfig.ResolutionWidth;
            if (_GameConfig.ResolutionHeight > 0)
                _ResolutionHeight = _GameConfig.ResolutionHeight;
        }

        //That game will need to patch DLL a load time before main exe starts
        protected override void AttachDebuggerEvents()
        {
            if (!_GameConfig.NoInputs)
                _GameLauncher.OnLoadedDll += LoadDllEvent;
        }

        #region Debugger Events

        #region EXCEPTION_DEBUG_EVENT

        protected override void ExceptionEvent(object sender, x86_x64_Debugger.ExceptionDebugEventArgs e)
        {
            x86_x64_Debugger Dbg = (x86_x64_Debugger)sender;
            uint dwThreadId = e.dwThreadId;

            //When started by X64 process, X86 target process run in Wow64 emulator for X86 and Exceptions events are not the same :
            //STATUS_BREAKPOINT is now replaced by STATUS_WX86_BREAKPOINT
            if (e.ExceptionInfo.ExceptionRecord.ExceptionCode == Win32.STATUS_WX86_BREAKPOINT)
            {
                Logger.WriteLog(" > ExceptionCode: STATUS_WX86_BREAKPOINT");
                Logger.WriteLog("ExceptionAddress = 0x" + e.ExceptionInfo.ExceptionRecord.ExceptionAddress.ToString(Dbg.HexStringFormat));

                if (_IsFirstException)
                {
                    Logger.WriteLog(" > Initital Breakpoint");
                    Apply_MemoryHacks();
                    _IsFirstException = false;
                }
                else
                {
                    if ((UInt32)e.ExceptionInfo.ExceptionRecord.ExceptionAddress == _JConfigDll_BaseAddress + _JConfigUnpacked_Breakpointstruct.MemoryOffset)
                    {
                        Logger.WriteLog(" > JVSEmuEA.dll unpacked breakpoint reached");
                        if (!RemoveBreakpoint(_JConfigUnpacked_Breakpointstruct, e.dwThreadId, _JConfigDll_BaseAddress))
                            return;

                        e.Handled = true;
                        SetHack_JConfig(); 
                        RaiseGameHookedEvent();
                    }
                }
            }
        }

        #endregion

        #region LOAD_DLL_DEBUG_EVENT

        protected override void LoadDllEvent(object sender, x86_x64_Debugger.LoadDllDebugEventArgs e)
        {
            x86_x64_Debugger Dbg = (x86_x64_Debugger)sender;
            IntPtr lpBaseOfDllLoad = e.LoadDllInfo.lpBaseOfDll;

            if (lpBaseOfDllLoad != IntPtr.Zero)
            {
                if (string.Equals(Path.GetFileName(e.DllPath), JCONFIGDLL_NAME, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.WriteLog("==> Wanted DLL found !");
                    //HANDLE should always be in 32Bits range (https://learn.microsoft.com/fr-fr/windows/win32/winprog64/interprocess-communication?redirectedfrom=MSDN)
                    Logger.WriteLog("  + hModule: 0x" + e.LoadDllInfo.hFile.ToString("X8"));
                    Logger.WriteLog("  + fUnicode: " + e.LoadDllInfo.fUnicode.ToString());

                    //At that point, the loaded dll has only the UPX stub that will unpack the original code
                    //Setting a breakpoint at the end of the unpacking process will allow to access original code bytes and mod it
                    _JConfigDll_BaseAddress = (UInt32)e.LoadDllInfo.lpBaseOfDll;
                    SetBreakpoint(_JConfigUnpacked_Breakpointstruct, _JConfigDll_BaseAddress);
                }
            }
        }

        #endregion

        #endregion

        #region Screen

        /// <summary>
        /// Convert client area pointer location to Game speciffic data for memory injection
        /// </summary>
        public override bool GameScale(VirtualPlayerController PlayerController)
        {
            if (_Process_Handle != IntPtr.Zero)
            {
                try
                {
                    double TotalResX = _ClientRect.Right - _ClientRect.Left;
                    double TotalResY = _ClientRect.Bottom - _ClientRect.Top;
                    Logger.WriteLog(" > Game Window Rect (Px) = [ " + TotalResX + "x" + TotalResY + " ]");

                    double dMinX = 0;
                    double dMinY = 0;
                    double dMaxX = 65535.0;
                    double dMaxY = 65535.0;
                    double dRangeX = dMaxX - dMinX + 1;
                    double dRangeY = dMaxY - dMinY + 1;

                    PlayerController.Computed_X = Convert.ToInt32(Math.Round(dRangeX * PlayerController.Computed_X / TotalResX));
                    PlayerController.Computed_Y = Convert.ToInt32(Math.Round(dRangeY * PlayerController.Computed_Y / TotalResY));
                    if (PlayerController.Computed_X < (int)dMinX)
                        PlayerController.Computed_X = (int)dMinX;
                    if (PlayerController.Computed_Y < (int)dMinY)
                        PlayerController.Computed_Y = (int)dMinY;
                    if (PlayerController.Computed_X > (int)dMaxX)
                        PlayerController.Computed_X = (int)dMaxX;
                    if (PlayerController.Computed_Y > (int)dMaxY)
                        PlayerController.Computed_Y = (int)dMaxY;

                    return true;
                }
                catch (Exception ex)
                {
                    Logger.WriteLog("Error scaling mouse coordonates to GameFormat : " + ex.Message.ToString());
                }
            }
            return false;
        }

        #endregion

        #region MemoryHack

        protected override void Apply_MemoryHacks()
        {
            //GameHooked event will be raised after a Breakpoint, once the DLL is fully loaded
            base.Apply_MemoryHacks();
        }

        #region Loader Hack
        protected override void Apply_LoaderMemoryHack()
        {
            //Setting Resolution
            WriteBytes(GameProcess_ModuleBaseAddress + _ResolutionWidth_Patch_Offset, BitConverter.GetBytes(_ResolutionWidth));
            WriteBytes(GameProcess_ModuleBaseAddress + _ResolutionHeight_Patch_Offset, BitConverter.GetBytes(_ResolutionHeight));

            if (_GameConfig.Windowed)
                SetHack_WindowedMode();

            if (_GameConfig.NoCursor)
            {
                if (CreateTransparentCursor())
                    SetHack_NoCursor();
            }

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Change byte value in initialisation procedure
        /// </summary>
        private void SetHack_WindowedMode()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov [esi+48],al
            CaveMemory.Write_StrBytes("88 46 48");
            //mov byte ptr [esi+08],00
            CaveMemory.Write_StrBytes("C6 46 08 00");

            //Inject it
            CaveMemory.InjectToOffset(_WindowedMode_InjectionStruct, "Windowed Mode");
        }

        /// <summary>
        /// Replacing call to LoadCursor() by  setting hCursor value in EAX
        /// </summary>
        private void SetHack_NoCursor()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov eax, _CustomTransparentCursorHandle
            CaveMemory.Write_StrBytes("B8");
            CaveMemory.Write_Bytes(BitConverter.GetBytes((UInt32)_CustomTransparentCursorHandle));
            //push ebx
            CaveMemory.Write_StrBytes("53");
            //mov [esp+70],eax
            CaveMemory.Write_StrBytes("89 44 24 70");

            //Inject it
            CaveMemory.InjectToOffset(_NoCursor_InjectionStruct, "No Cursor");
        }

        #endregion        

        #region Inputs Hack

        protected override void Apply_InputsMemoryHack()
        {
            Create_InputsDataBank();
            _JConfigDll_Path_CaveAddress = InputsDatabank_Address;       //char[255]
            _JConfigSettingsData_CaveAddress = InputsDatabank_Address + 0x120;  //244 Bytes
            _JConfigInputsData_CaveAddress = InputsDatabank_Address + 0x220;    //408 Bytes

            //Writing the DLL path to load it with LoadLibraryA();
            string JconfigDllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Properties.Resources.DATA_PAYLOADS_FOLDER, "JConfig", JCONFIGDLL_NAME);
            WriteBytes(_JConfigDll_Path_CaveAddress, Encoding.ASCII.GetBytes(JconfigDllPath));

            //Fedding the content of ring_config.bin directly to the DLL, removing the need of the file
            //This is almost "no options activated at all" config for JConfig.
            WriteBytes(_JConfigSettingsData_CaveAddress, new byte[]{
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x3C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xD0, 0x02, 0x00, 0x00, 0x00, 0x05, 0x00, 0x00, 0xD0, 0x02, 0x00, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x32, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
            });

            SetHack_Bootloader();

            //Blocking input from Jconfig
            SetNops(GameProcess_ModuleBaseAddress, _Nop_Buttons);
            SetNops(GameProcess_ModuleBaseAddress, _Nop_AxisX);
            SetNops(GameProcess_ModuleBaseAddress, _Nop_AxisY);

            //Blocking "Screen touched clear to 0" loop
            //SetNops(GameProcess_ModuleBaseAddress, _Nop_BtnTriggerReset);

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// At .exe entry, adding a small codecave to call LoadLibraryA() with JConfig dll
        /// </summary>
        private void SetHack_Bootloader()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //push _JConfigDll_Path_CaveAddress
            CaveMemory.Write_StrBytes("68");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_JConfigDll_Path_CaveAddress));
            //call _LoadLibraryA();
            CaveMemory.Write_StrBytes("FF 15");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(GameProcess_ModuleBaseAddress + _LoadLibraryA_Ptr_Offset));
            //call InitialCallAddress
            CaveMemory.Write_call(GameProcess_ModuleBaseAddress + _InitialCall_Offset);

            //Inject it
            CaveMemory.InjectToOffset(_BootLoader_InjectionStruct, "Bootloader");
        }

        /// <summary>
        /// Editing Ring_IO.dll so that the data normaally read in the local ring_config.bin is relaced by some data directly by U-Shoot
        /// ring_config has all kind of options for the emulator layer and data is mandatory
        /// </summary>
        private void SetHack_JConfig()
        {
            SetHack_JConfigInputs();
            SetHack_JConfigSettings();
        }

        /// <summary>
        /// Replace reading "monitor_misc.bin" by a custom buffer
        /// </summary>
        private void SetHack_JConfigSettings()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, _JConfigDll_BaseAddress);

            //push edi
            CaveMemory.Write_StrBytes("57");
            //push ecx
            CaveMemory.Write_StrBytes("51");
            //mov esi,_RingConfigData_CaveAddress
            CaveMemory.Write_StrBytes("BE");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_JConfigSettingsData_CaveAddress));
            //mov edi,RingIo.Dll+_RingIo_DataConfigBuffer_Offset
            CaveMemory.Write_StrBytes("BF");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_JConfigDll_BaseAddress + _JConfig_SettingsBuffer_Offset));
            //mov ecx,0000003D
            CaveMemory.Write_StrBytes("B9 3D 00 00 00");
            //repe movsd
            CaveMemory.Write_StrBytes("F3 A5");
            //mov esi,00000000
            CaveMemory.Write_StrBytes("BE 00 00 00 00");
            //pop ecx
            CaveMemory.Write_StrBytes("59");
            //pop edi
            CaveMemory.Write_StrBytes("5F");

            //Inject it
            CaveMemory.InjectToOffset(_JconfigSettings_InjectionStruct, "JConfig Settings");
        }

        /// <summary>
        /// Replace reading "monitor_input.bin" by a custom buffer
        /// </summary>
        private void SetHack_JConfigInputs()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, _JConfigDll_BaseAddress);

            //push edi
            CaveMemory.Write_StrBytes("57");
            //push ecx
            CaveMemory.Write_StrBytes("51");
            //mov esi,_RingConfigData_CaveAddress
            CaveMemory.Write_StrBytes("BE");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_JConfigInputsData_CaveAddress));
            //mov edi,RingIo.Dll+_RingIo_DataConfigBuffer_Offset
            CaveMemory.Write_StrBytes("BF");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_JConfigDll_BaseAddress + _JConfig_InputsBuffer_Offset));
            //mov ecx,00000066
            CaveMemory.Write_StrBytes("B9 66 00 00 00");
            //repe movsd
            CaveMemory.Write_StrBytes("F3 A5");
            //mov esi,00000000
            CaveMemory.Write_StrBytes("BE 00 00 00 00");
            //pop ecx
            CaveMemory.Write_StrBytes("59");
            //pop edi
            CaveMemory.Write_StrBytes("5F");

            //Inject it
            CaveMemory.InjectToOffset(_JconfigInputs_InjectionStruct, "JConfig Settings");
        }

        #endregion

        #region Outputs Hack

        protected override void Apply_OutputsMemoryHack()
        {
            Create_OutputsDataBank();
            _CtmDamage_CaveAddress = OutputsDatabank_Address;

            SetHack_CustomDamageOutput();

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// This codecave will intercept the game's procedure to decrease timer due to a hit (= damaged)
        /// </summary>
        private void SetHack_CustomDamageOutput()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov [_CtmDamage_CaveAddress], 1
            CaveMemory.Write_StrBytes("C7 05");
            byte[] b = BitConverter.GetBytes(_CtmDamage_CaveAddress);
            CaveMemory.Write_Bytes(b);
            CaveMemory.Write_StrBytes("01 00 00 00");
            //fld dword ptr [esp+04]
            CaveMemory.Write_StrBytes("D9 44 24 04");
            //fadd dword ptr [ecx+0C]
            CaveMemory.Write_StrBytes("D8 41 0C");

            //Inject it
            CaveMemory.InjectToOffset(_OutputDamage_InjectionStruct, "Damage");
        }
        #endregion

        #region No Crosshair Hack

        protected override void Apply_NoCrosshairMemoryHack()
        {

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        #endregion

        #endregion

        #region Inputs

        protected override void GameController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.ButtonName.Equals("EXIT"))
            {
                Close();
            }
            else if (e.ButtonName.Equals("COIN"))
            {
                Apply_OR_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset, 0x40);
                UInt32 CoinIns_Address = ReadUInt32(GameProcess_ModuleBaseAddress + _CoinsIn_Ptr_Offset);
                if (CoinIns_Address != 0)
                    WriteByte(CoinIns_Address + 0x4C, 0x01);
            }
            else if (e.ButtonName.Equals("SERVICE"))
            {
                Apply_OR_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 2, 0x40);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                Apply_OR_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 3, 0x80);
            }
            else if (e.ButtonName.Equals("ENTER"))
            {
                Apply_OR_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 1, 0x04);
            }
            else if (e.ButtonName.Equals("CANON"))
            {
                Apply_OR_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 2, 0x08);
            }
        }

        protected override void GameController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.ButtonName.Equals("COIN"))
            {
                Apply_AND_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset, 0xBF);
            }
            else if (e.ButtonName.Equals("SERVICE"))
            {
                Apply_AND_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 2, 0xBF);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                Apply_AND_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 3, 0x7F);
            }
            else if (e.ButtonName.Equals("ENTER"))
            {
                Apply_AND_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 1, 0xFB);
            }
            else if (e.ButtonName.Equals("CANON"))
            {
                Apply_AND_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 2, 0xF7);
            }
        }

        protected override void UpdateAxis(PlayerID Id, int X, int Y)
        { }

        protected override void PlayerController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("TRIGGER"))
                {
                    VirtualPlayerController c = (VirtualPlayerController)sender;
                    WriteBytes(GameProcess_ModuleBaseAddress + _AxisX_Offset, BitConverter.GetBytes(c.Computed_X));
                    WriteBytes(GameProcess_ModuleBaseAddress + _AxisY_Offset, BitConverter.GetBytes(c.Computed_Y));
                    WriteByte(GameProcess_ModuleBaseAddress + _ScreenTouched_Offset, 0x01);
                    System.Threading.Thread.Sleep(20);
                    WriteByte(GameProcess_ModuleBaseAddress + _ScreenTouched_Offset, 0x00);
                }
                else if (e.ButtonName.Equals("START"))
                {
                    int iMask = 0x20 >> (int)PlayerIndex;
                    Apply_OR_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 2, (byte)iMask);
                }
            }
        }
        protected override void PlayerController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("START"))
                {
                    int iMask = 0x20 >> (int)PlayerIndex;
                    Apply_AND_ByteMask(GameProcess_ModuleBaseAddress + _Buttons_Offset + 2, (byte)~iMask);
                }
            }
        }

        #endregion

        #region Outputs


        /// <summary>
        /// Create the Output list that we will be looking for and forward to MameHooker
        /// </summary>
        protected override void CreateOutputList()
        {
            _Outputs = new List<GameOutput>()
            {
                new GameOutput(OutputId.P1_LmpStart),
                new GameOutput(OutputId.P2_LmpStart),
                new GameOutput(OutputId.LmpCannonBtn),
                new GameOutput(OutputId.LmpCannon_R),
                new GameOutput(OutputId.LmpCannon_G),
                new GameOutput(OutputId.LmpCannon_B),
                //Need to separate Attract from game
                //new AsyncGameOutput(OutputId.P1_Damaged, MameOutputHelper.CustomDamageDelay, 100, 0),
                //new AsyncGameOutput(OutputId.P2_Damaged, MameOutputHelper.CustomDamageDelay, 100, 0),
                new GameOutput(OutputId.Credits)
            };

        }

        /// <summary>
        /// Update all Outputs values before sending them to MameHooker
        /// </summary>
        public override void UpdateOutputValues()
        {
            //Original Outputs
            SetOutputValue(OutputId.P1_LmpStart, ReadByte(GameProcess_ModuleBaseAddress + _Lamps_Offset + 1));
            SetOutputValue(OutputId.P2_LmpStart, ReadByte(GameProcess_ModuleBaseAddress + _Lamps_Offset + 7));
            SetOutputValue(OutputId.LmpCannonBtn, ReadByte(GameProcess_ModuleBaseAddress + _Lamps_Offset + 3));
            SetOutputValue(OutputId.LmpCannon_R, ReadByte(GameProcess_ModuleBaseAddress + _Lamps_Offset + 9));
            SetOutputValue(OutputId.LmpCannon_G, ReadByte(GameProcess_ModuleBaseAddress + _Lamps_Offset + 5));
            SetOutputValue(OutputId.LmpCannon_B, ReadByte(GameProcess_ModuleBaseAddress + _Lamps_Offset + 11));

            //Custom Outputs:
            //[Damaged] custom Output
            /*if (ReadByte(_CtmDamage_CaveAddress) == 1)
            {
                SetOutputValue(OutputId.P1_Damaged, 1);
                SetOutputValue(OutputId.P2_Damaged, 1);
                WriteByte(_CtmDamage_CaveAddress, 0x00);
            }*/

            //Credits
            UInt32 Credits_Address = ReadUInt32(GameProcess_ModuleBaseAddress + _Credits_Ptr_Offset);
            if (Credits_Address != 0)
                SetOutputValue(OutputId.Credits, ReadByte(Credits_Address + 4));
            else
                SetOutputValue(OutputId.Credits, ReadByte(0));
        }

        #endregion
    }
}
