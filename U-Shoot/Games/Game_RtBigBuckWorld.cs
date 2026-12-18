using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UsCore.Config;
using UsCore.Logging;
using UsCore.MameOutput;
using UsCore.Memory;
using UsCore.VirtualControllers;

namespace U_Shoot.Games
{
    public class Game_RtBigBuckWorld : BaseGame32
    {
        protected override bool PATCH_PEB_DEBUG_FLAG { get { return false; } }

        private const string BBW_120US_DESC = "Big Buck World - 01.20.00.US";

        private const string ELFPATH_OPTION = "Game ELF [game]";
        private const string LIBSPATH_OPTION = "Extra [libs] folder";
        private const string LOADEROPTIONS_OPTION = "LinuxLoader options";
        private const string NOSPLASH_OPTION = "No Splash Screen";

        #region LOADER MEMORY ADDRESSES                
        //Check instruction for game loaded
        private UInt32 _GameLoaded_Check_Address = 0x0820D02C;

        private UInt32 _RegistrationCountdown_Patch_Address = 0x0812AB84;
        #endregion

        #region INPUTS MEMORY ADDRESSES    
        private InjectionStruct32 _InputBuffer_InjectionStruct = new InjectionStruct32(0x0820D041, 6);

        //Custom Data
        private UInt32 _InputBufferBtn_CaveAddress;
        private UInt32 _InputBufferAxes_CaveAddress;
        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _Outputs_Base_Address = 0x097BE1C0;
        private UInt32 _Ammo_BaseAddress = 0x92DE140;
        private InjectionStruct32 _Recoil_InjectionStruct = new InjectionStruct32(0x080F866F, 7);
        private InjectionStruct32 _Lamps_InjectionStruct = new InjectionStruct32(0x08209462, 5);
        //private InjectionStruct32 _Recoil_InjectionStruct = new InjectionStruct32(0x083D8C5E, 8);

        //Custom Data
        private UInt32 _Ammo_CaveAddress;
        private UInt32 _Recoil_CaveAddress;
        private UInt32 _Lamps_CaveAddress;
        #endregion

        public Game_RtBigBuckWorld(GameConfig Config) : base(Config)
        {
            _KnownMd5Prints.Add(BBW_120US_DESC, "e8317b1851560a4a627ffdfda02a73b4");

            string ElfPath = _GameConfig.GetStringOption(ELFPATH_OPTION);

            string LibsPath = Path.Combine(Directory.GetParent(Path.GetDirectoryName(ElfPath)).ToString(), "libs");

            _GameLauncher.Add_CmdLine_Arg("\"" + ElfPath + "\" " + _GameConfig.GetStringOption(LOADEROPTIONS_OPTION));
            _GameLauncher.Add_CmdLine_Arg("-L \"" + LibsPath + "\"");
            _GameLauncher.AddEnvironmentVariableBlock = true;

            _GameLauncher.AddEnvironmentVariable("GT_NOSPLASH", "1");            

            if (_GameConfig.HideConsole)
            {
                _GameLauncher.RedirectOutputsToNull = true;
                _GameLauncher.CreateNoWindow = true;
            }

            /*_GameLauncher.AddEnvironmentVariable("GT_WIN_W", "1280");
            _GameLauncher.AddEnvironmentVariable("GT_WIN_H", "720");
            _GameLauncher.AddEnvironmentVariable("GT_FULLSCREEN", "0");*/

            _GameLauncher.DisableDebugger = true;
        }

        protected override void ProcessTimerTick_Unhooked_CheckProc()
        {
            try
            {
                //To make sure LinuxLoader has loaded the rom entirely, we're looking for some random instruction to be present in memory before starting
                byte[] buffer = ReadBytes(_GameLoaded_Check_Address, 3);
                if (buffer.SequenceEqual(new byte[] { 0x89, 0x44, 0x24 }))
                {
                    Logger.WriteLog(BBW_120US_DESC + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[BBW_120US_DESC];
                }
                else
                {
                    Logger.WriteLog("Game not Loaded, waiting...");
                    return;
                }

                CheckMd5(_GameConfig.GetStringOption(ELFPATH_OPTION), _KnownMd5Prints);
                ReadGameDataFromMd5Hash(GAMEDATA_FOLDER);
                Apply_MemoryHacks();
            }
            catch (Exception Ex)
            {
                Logger.WriteLog("Error waiting for the game to be loaded : " + Ex.Message);
            }
        }

        protected override void Run_ProcessCreatedMd5Check()
        {
            //No need to check the linuxloader.exe program
            //Instead, ROM will be checked once loaded
        }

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
                    double dMaxX = 639.0;
                    double dMaxY = 479.0;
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
            base.Apply_MemoryHacks();
            RaiseGameHookedEvent();
        }

        #region Loader Hack

        protected override void Apply_LoaderMemoryHack()
        {
            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");

            //Replacing the 2mn countdown screen duration by 0
            WriteByte(_RegistrationCountdown_Patch_Address, 0x00);
        }

        #endregion        

        #region Inputs Hack

        protected override void Apply_InputsMemoryHack()
        {
            Create_InputsDataBank();
            _InputBufferBtn_CaveAddress = InputsDatabank_Address;
            _InputBufferAxes_CaveAddress = InputsDatabank_Address + 0x13;

            //Button Buffer Init
            WriteBytes(_InputBufferBtn_CaveAddress, new byte[] { 0x0A, 0x53, 0x38, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x0D });
            //Axes Buffer Init (P1, P2)
            WriteBytes(_InputBufferAxes_CaveAddress, new byte[] { 0x0A, 0x64, 0x46, 0x30, 0x30, 0x30, 0x30, 0x30, 0x45, 0x46, 0x30, 0x31, 0x33, 0x46, 0x0D });
            WriteBytes(_InputBufferAxes_CaveAddress + 0x0F, new byte[] { 0x0A, 0x44, 0x46, 0x30, 0x30, 0x30, 0x30, 0x30, 0x45, 0x46, 0x30, 0x31, 0x33, 0x46, 0x0D });

            SetHack_InputBuffer();

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Replacing the buffer read by the game, which is originally injected by the custom linuxloader
        /// </summary>
        private void SetHack_InputBuffer()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov [ebp-110], eax
            CaveMemory.Write_StrBytes("89 85 F0 FE FF FF");
            //cmp [ebp-108], 3038530A  -> "[0x0A]S80" header
            CaveMemory.Write_StrBytes("81 BD F8 FE FF FF 0A 53 38 30");
            //jne Exit
            CaveMemory.Write_StrBytes("75 18");
            //push esi
            CaveMemory.Write_StrBytes("56");
            //push edi
            CaveMemory.Write_StrBytes("57");
            //push ecx
            CaveMemory.Write_StrBytes("51");
            //mov esi,_InputBuffer_CaveAddress
            CaveMemory.Write_StrBytes("BE");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_InputBufferBtn_CaveAddress));
            //lea edi,[ebp-108]
            CaveMemory.Write_StrBytes("8D BD F8 FE FF FF");
            //mov ecx,00000031
            CaveMemory.Write_StrBytes("B9 31 00 00 00");
            //repe movsb
            CaveMemory.Write_StrBytes("F3 A4");
            //pop ecx
            CaveMemory.Write_StrBytes("59");
            //pop edi
            CaveMemory.Write_StrBytes("5F");
            //pop esi
            CaveMemory.Write_StrBytes("5E");
            //Exit:

            CaveMemory.InjectToAddress(_InputBuffer_InjectionStruct, "Input Buffer");
        }

        #endregion

        #region Outputs Hack

        protected override void Apply_OutputsMemoryHack()
        {
            Create_OutputsDataBank();
            _Ammo_CaveAddress = OutputsDatabank_Address;
            _Recoil_CaveAddress = OutputsDatabank_Address + 4;
            _Lamps_CaveAddress = OutputsDatabank_Address + 0x10;

            SetHack_Recoil();
            SetHack_Lamps();
            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Intercepting Amo count decrease operation
        /// </summary>
        private void SetHack_Recoil()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov byte ptr [esi+_Recoil_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 86");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Recoil_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //dec [esi*8+_Ammo_BaseAddress]
            CaveMemory.Write_StrBytes("FF 0C F5");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Ammo_BaseAddress));
            //mov edx,[esi*8+_Ammo_BaseAddress]
            CaveMemory.Write_StrBytes("8B 14 F5");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Ammo_BaseAddress));
            //mov [esi+_Ammo_CaveAddress],dl
            CaveMemory.Write_StrBytes("88 96");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Ammo_CaveAddress));

            CaveMemory.InjectToAddress(_Recoil_InjectionStruct, "Recoil");
        }

        /// <summary>
        /// That procedure is called when the game set a LAMP value, but the first instruction is replaced with a jump to linuxloader.exe
        /// and the rest of the procedure does not work  to set bytes values
        /// Reading the linuxloader jump to reproduce it in the codecave, while reading the lamps signals before that
        /// </summary>
        private void SetHack_Lamps()
        {
            Int32 LinuxLoader_JmpOffset = ReadInt32(_Lamps_InjectionStruct.InjectionOffset + 1);
            UInt32 LinuxLoaderJmpAddress = (uint)(_Lamps_InjectionStruct.InjectionOffset + LinuxLoader_JmpOffset + 5);

            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //cmp dword ptr [esp+04],11
            CaveMemory.Write_StrBytes("83 7C 24 04 11");
            //jne Exit
            CaveMemory.Write_StrBytes("75 13");
            //push eax
            CaveMemory.Write_StrBytes("50");
            //push ebx
            CaveMemory.Write_StrBytes("53");
            //mov eax,[esp+10]
            CaveMemory.Write_StrBytes("8B 44 24 10");
            //mov ebx,[esp+14]
            CaveMemory.Write_StrBytes("8B 5C 24 14");
            //add eax,_Lamps_CaveAddress
            CaveMemory.Write_StrBytes("05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Lamps_CaveAddress));
            //mov [eax],bl
            CaveMemory.Write_StrBytes("88 18");
            //pop ebx
            CaveMemory.Write_StrBytes("5B");
            //pop eax
            CaveMemory.Write_StrBytes("58");

            //ExitProcessEvent:
            //jmp linuxloader.exe+????
            CaveMemory.Write_jmp(LinuxLoaderJmpAddress);

            CaveMemory.InjectToAddress(_Lamps_InjectionStruct, "Lamps");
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
            else if (e.ButtonName.Equals("COIN 1"))
            {
                UpdateButtonSlot(10);
            }
            else if (e.ButtonName.Equals("COIN 2"))
            {
                UpdateButtonSlot(11);
            }
            else if (e.ButtonName.Equals("VOLUME UP"))
            {
                UpdateButtonSlot(12);
            }
            else if (e.ButtonName.Equals("VOLUME DOWN"))
            {
                UpdateButtonSlot(13);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                UpdateButtonSlot(14);
            }
            else if (e.ButtonName.Equals("SERVICE"))
            {
                UpdateButtonSlot(15);
            }
            else if (e.ButtonName.Equals("BILL"))
            {
                UpdateButtonSlot(17);
            }
        }

        protected override void GameController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.ButtonName.Equals("COIN 1"))
            {
                UpdateButtonSlot(10);
            }
            else if (e.ButtonName.Equals("COIN 2"))
            {
                UpdateButtonSlot(11);
            }
            else if (e.ButtonName.Equals("VOLUME UP"))
            {
                UpdateButtonSlot(12);
            }
            else if (e.ButtonName.Equals("VOLUME DOWN"))
            {
                UpdateButtonSlot(13);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                UpdateButtonSlot(14);
            }
            else if (e.ButtonName.Equals("SERVICE"))
            {
                UpdateButtonSlot(15);
            }
            else if (e.ButtonName.Equals("BILL"))
            {
                UpdateButtonSlot(17);
            }
        }

        protected override void UpdateAxis(PlayerID Id, int X, int Y)
        {
            if (Id != PlayerID.None)
            {
                string sX = ((UInt16)X).ToString("X4");
                string sY = ((UInt16)Y).ToString("X4");

                WriteBytes(_InputBufferAxes_CaveAddress + 6 + (15 * (uint)Id), Encoding.ASCII.GetBytes(sY));
                WriteBytes(_InputBufferAxes_CaveAddress + 10 + (15 * (uint)Id), Encoding.ASCII.GetBytes(sX));
            }
        }

        protected override void PlayerController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("TRIGGER"))
                {
                    UpdateButtonSlot(4 + PlayerIndex);
                    WriteByte(_InputBufferAxes_CaveAddress + 3 + (15 * PlayerIndex), 0x33);
                }
                else if (e.ButtonName.Equals("PUMP"))
                {
                    UpdateButtonSlot(6 + PlayerIndex);
                }
                else if (e.ButtonName.Equals("START"))
                {
                    UpdateButtonSlot(8 + PlayerIndex);
                }
            }
        }
        protected override void PlayerController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("TRIGGER"))
                {
                    UpdateButtonSlot(4 + PlayerIndex);
                    WriteByte(_InputBufferAxes_CaveAddress + 3 + (15 * PlayerIndex), 0x30);
                }
                else if (e.ButtonName.Equals("PUMP"))
                {
                    UpdateButtonSlot(6 + PlayerIndex);
                }
                else if (e.ButtonName.Equals("START"))
                {
                    UpdateButtonSlot(8 + PlayerIndex);
                }
            }
        }

        /// <summary>
        /// Each input change increments a slot value stored as a char '0' -> 'F'
        /// </summary>
        /// <param name="Offset"></param>
        private void UpdateButtonSlot(uint Offset)
        {
            int iValue = ReadByte(_InputBufferBtn_CaveAddress + Offset);
            if (iValue == 0x39)         //'9'
                iValue = 0x41;          //'A'
            else if (iValue == 0x46)    //'F'
                iValue = 0x30;          //'0'
            else
                iValue++;
                
            WriteByte(_InputBufferBtn_CaveAddress + Offset, (byte)iValue);
        }

        #endregion

        #region Outputs

        /// <summary>
        /// Create the Output list that we will be looking for and forward to MameHooker
        /// </summary>
        protected override void CreateOutputList()
        {
            _Outputs = new List<GameOutput>
            {
                new GameOutput(OutputId.P1_LmpStart),
                new GameOutput(OutputId.P2_LmpStart),
                new AsyncGameOutput(OutputId.P1_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0),
                new AsyncGameOutput(OutputId.P2_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0)
            };
        }

        /// <summary>
        /// Update all Outputs values before sending them to MameHooker
        /// </summary>
        public override void UpdateOutputValues()
        {
            //Original Outputs
            //byte bLamp = ReadByte(_Outputs_Base_Address + 0x1D0);

            ////Original Outputs
            //SetOutputValue(OutputId.P1_LmpStart, bLamp >> 5 & 0x01);
            //SetOutputValue(OutputId.P2_LmpStart, bLamp >> 7 & 0x01);

            SetOutputValue(OutputId.P1_LmpStart, ReadByte(_Lamps_CaveAddress));
            SetOutputValue(OutputId.P2_LmpStart, ReadByte(_Lamps_CaveAddress + 1));

            for (uint i = 0; i < _GameConfig.PlayerCount; i++)
            {
                if (ReadByte(_Recoil_CaveAddress + i) == 1)
                {
                    SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                    WriteByte(_Recoil_CaveAddress + i, 0);
                }
            }
        }

        #endregion
    }
}
