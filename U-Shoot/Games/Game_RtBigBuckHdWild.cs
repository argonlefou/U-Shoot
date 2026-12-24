using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UsCore.Config;
using UsCore.Logging;
using UsCore.MameOutput;
using UsCore.Memory;
using UsCore.VirtualControllers;

namespace U_Shoot.Games
{
    public class Game_RtBigBuckHdWild : BaseGame32
    {
        protected override string GAMEDATA_FOLDER { get { return @"Rawthrills\bbhdw"; } }
        protected override bool PATCH_PEB_DEBUG_FLAG { get { return false; } }

        private const string BBHDW_829_DESC = "Big Buck HD Wild - 08.29";
        private const string BBHDW_840_DESC = "Big Buck HD Wild - 08.40";

        private const string ELFPATH_OPTION = "Game ELF [game]";
        private const string LOADEROPTIONS_OPTION = "LinuxLoader options";

        #region LOADER MEMORY ADDRESSES                
        //Check instruction for game loaded
        private UInt32 _GameLoaded_Check_Address = 0x0827171B;
        #endregion

        #region INPUTS MEMORY ADDRESSES    
        private InjectionStruct32 _GunAxes_InjectionStruct = new InjectionStruct32(0x085DB2BA, 5);
        private InjectionStruct32 _GunButtons_InjectionStruct = new InjectionStruct32(0x085DABFE, 5);

        //Custom Data
        private UInt32 _InputBufferGunBtn_CaveAddress;
        private UInt32 _InputBufferAxes_CaveAddress;
        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _Lamps_Patch_Address = 0x08271768;
        private UInt32 _Lamps_Base_Address = 0x09329B84;
        private UInt32 _P1_Struct_Address = 0x08CCA340;
        private UInt32 _NormalMode_Ammo_Address = 0x08CCC630;
        private InjectionStruct32 _Damage_InjectionStruct = new InjectionStruct32(0x0809CACB, 7);
        private InjectionStruct32 _Recoil1_InjectionStruct = new InjectionStruct32(0x080A039C, 6);
        private InjectionStruct32 _Recoil2_InjectionStruct = new InjectionStruct32(0x08103F3E, 6);

        //Custom Values
        private UInt32 _RecoilStatus_CaveAddress = 0;
        private UInt32 _DamageStatus_CaveAddress = 0;
        #endregion

        public Game_RtBigBuckHdWild(GameConfig Config) : base(Config)
        {            
            _KnownMd5Prints.Add(BBHDW_829_DESC, "31afe37c40250bcd2df9bacdaa2b651f"); 
            _KnownMd5Prints.Add(BBHDW_840_DESC, "bc9d7347603f53e57bfd09e4b0fdbb3c");

            string GamePath = Path.GetDirectoryName(_GameConfig.GetStringOption(ELFPATH_OPTION));
            _GameLauncher.Set_CmdLine_Args("-g \"" + GamePath + "\" " + _GameConfig.GetStringOption(LOADEROPTIONS_OPTION));

            if (_GameConfig.HideConsole)
            {
                _GameLauncher.RedirectOutputsToNull = true;
                _GameLauncher.CreateNoWindow = true;
            }

            _GameLauncher.DisableDebugger = true;
        }

        protected override void ProcessTimerTick_Unhooked_CheckProc()
        {
            try
            {
                //To make sure LinuxLoader has loaded the rom entirely, we're looking for some random instruction to be present in memory before starting
                byte[] buffer = ReadBytes(_GameLoaded_Check_Address, 3);
                if (buffer.SequenceEqual(new byte[] { 0xB8, 0x87, 0xD2 }))
                {
                    Logger.WriteLog(BBHDW_829_DESC + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[BBHDW_829_DESC];
                }
                else if (buffer.SequenceEqual(new byte[] { 0x55, 0x89, 0xE5 }))
                {
                    Logger.WriteLog(BBHDW_840_DESC + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[BBHDW_840_DESC];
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

                    //Final value will be float [0.0, 1.0]
                    //Inverted Y
                    double dMinX = 0;
                    double dMinY = 0;
                    double dMaxX = 1000.0;
                    double dMaxY = 1000.0;

                    PlayerController.Computed_X = Convert.ToInt32(Math.Round(dMaxX * PlayerController.Computed_X / TotalResX));
                    PlayerController.Computed_Y = Convert.ToInt32(Math.Round(dMaxY * (1 - PlayerController.Computed_Y / TotalResY)));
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
        }

        #endregion        

        #region Inputs Hack

        protected override void Apply_InputsMemoryHack()
        {
            Create_InputsDataBank();
            _InputBufferGunBtn_CaveAddress = InputsDatabank_Address;
            _InputBufferAxes_CaveAddress = InputsDatabank_Address + 0x20;

            SetHack_GunButtons();
            SetHack_GunAxes();
            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Read buttons event count (increased with each press / release)
        /// </summary>
        private void SetHack_GunButtons()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //push ecx
            CaveMemory.Write_StrBytes("51");
            //mov eax,15030100
            CaveMemory.Write_StrBytes("B8");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_InputBufferGunBtn_CaveAddress));
            //mov ecx,[esp+08]
            CaveMemory.Write_StrBytes("8B 4C 24 08");
            //shl ecx,04
            CaveMemory.Write_StrBytes("C1 E1 04");
            //add eax,ecx
            CaveMemory.Write_StrBytes("01 C8");
            //mov ecx,[esp+0C]
            CaveMemory.Write_StrBytes("8B 4C 24 0C");
            //shl ecx,02
            CaveMemory.Write_StrBytes("C1 E1 02");
            //add eax,ecx
            CaveMemory.Write_StrBytes("01 C8");
            //mov eax,[eax]
            CaveMemory.Write_StrBytes("8B 00");
            //pop ecx
            CaveMemory.Write_StrBytes("59");
            //ret
            CaveMemory.Write_StrBytes("C3");

            CaveMemory.InjectToAddress(_GunButtons_InjectionStruct, "Gun Buttons");
        }

        private void SetHack_GunAxes()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //push ecx
            CaveMemory.Write_StrBytes("51");
            //mov eax,[esp+08]
            CaveMemory.Write_StrBytes("8B 44 24 08");
            //shl eax,03
            CaveMemory.Write_StrBytes("C1 E0 03");
            //add eax,_InputBufferAxes_CaveAddress
            CaveMemory.Write_StrBytes("05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_InputBufferAxes_CaveAddress));
            //mov eax,[eax]
            CaveMemory.Write_StrBytes("8B 00");
            //mov ecx,[esp+0C]
            CaveMemory.Write_StrBytes("8B 4C 24 0C");
            //mov [ecx],eax
            CaveMemory.Write_StrBytes("89 01");
            //mov ecx,[esp+10]
            CaveMemory.Write_StrBytes("8B 4C 24 10");
            //mov eax,[esp+08]
            CaveMemory.Write_StrBytes("8B 44 24 08");
            //shl eax,03
            CaveMemory.Write_StrBytes("C1 E0 03");
            //add eax,_InputBufferAxes_CaveAddress+4
            CaveMemory.Write_StrBytes("05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_InputBufferAxes_CaveAddress + 4));
            //mov eax,[eax]
            CaveMemory.Write_StrBytes("8B 00");
            //mov [ecx],eax
            CaveMemory.Write_StrBytes("89 01");
            //pop ecx
            CaveMemory.Write_StrBytes("59");
            //ret
            CaveMemory.Write_StrBytes("C3");

            CaveMemory.InjectToAddress(_GunAxes_InjectionStruct, "Gun Axes");
        }

        #endregion

        #region Outputs Hack

        protected override void Apply_OutputsMemoryHack()
        {
            Create_OutputsDataBank();
            _RecoilStatus_CaveAddress = OutputsDatabank_Address;
            _DamageStatus_CaveAddress = OutputsDatabank_Address + 4;

            //Game is checking something (returning wrong) and sets an error value instead of storing Lamps float values
            //Patching it so that we can read the Lamps values later
            //WriteByte(_Lamps_Patch_Address, 0xEB);

            SetHack_Damage();
            SetHack_Recoil1();
            SetHack_Recoil2();

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Intercep call to log damage taken by a player to set a custom flag to "1"
        /// </summary>
        private void SetHack_Damage()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov byte ptr [eax + _DamageStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 80");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_DamageStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");

            //add eax,01
            CaveMemory.Write_StrBytes("83 C0 01");
            //mov [esp+0C],eax
            CaveMemory.Write_StrBytes("89 44 24 0C");
            
            //Inject it
            CaveMemory.InjectToAddress(_Damage_InjectionStruct, "Damage");
        }

        /// <summary>
        /// Intercep ammo decrease procedure (special game mode)
        /// But according to the "no pump to reload setting" game might not be decreasing ammo count
        /// Codecave must be placed at the setting test and thus use a hardcoded value that will be read in the original instruction to maintain compatibility with another dump
        /// Player ID is in EBX
        /// </summary>
        private void SetHack_Recoil1()
        {    
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov eax,[edx+68]
            CaveMemory.Write_StrBytes("8B 42 68");
            //sub eax,01
            CaveMemory.Write_StrBytes("83 E8 01");
            //mov byte ptr [ebx+_RecoilStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 83");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_RecoilStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");

            //Inject it
            CaveMemory.InjectToAddress(_Recoil1_InjectionStruct, "Recoil 1");
        }

        /// <summary>
        /// Intercep ammo decrease procedure (normal game mode)
        /// Player ID is in EBX
        /// </summary>
        private void SetHack_Recoil2()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov eax,[ebp-1C]
            CaveMemory.Write_StrBytes("8B 45 E4");
            //shl esi,05
            CaveMemory.Write_StrBytes("C1 E6 05");
            //mov byte ptr [ebx+_RecoilStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 83");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_RecoilStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");

            //Inject it
            CaveMemory.InjectToAddress(_Recoil2_InjectionStruct, "Recoil 2");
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

            }
            else if (e.ButtonName.Equals("TEST"))
            {

            }
        }

        protected override void GameController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.ButtonName.Equals("TEST"))
            {

            }
        }

        protected override void UpdateAxis(PlayerID Id, int X, int Y)
        {
            if (Id != PlayerID.None)
            {
                float fX = (float)X / 1000.0f;
                float fY = (float)Y / 1000.0f;

                byte[] bufferX = BitConverter.GetBytes(fX);
                byte[] bufferY = BitConverter.GetBytes(fY);

                WriteBytes(_InputBufferAxes_CaveAddress + (uint)Id * 8, bufferX);
                WriteBytes(_InputBufferAxes_CaveAddress + 4 + (uint)Id * 8, bufferY);
            }
        }

        protected override void PlayerController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("TRIGGER"))
                {
                    UpdateButtonSlot(PlayerIndex, 0);
                }
                else if (e.ButtonName.Equals("PUMP"))
                {
                    UpdateButtonSlot(PlayerIndex, 1);
                }
                else if (e.ButtonName.Equals("START"))
                {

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
                    UpdateButtonSlot(PlayerIndex, 0);
                }
                else if (e.ButtonName.Equals("PUMP"))
                {
                    UpdateButtonSlot(PlayerIndex, 1);
                }
                else if (e.ButtonName.Equals("START"))
                {

                }
            }
        }

        /// <summary>
        /// Each input change increments a slot value
        /// </summary>
        /// <param name="Offset"></param>
        private void UpdateButtonSlot(uint PlayerId, uint SlotId)
        {
            uint Offset = PlayerId * 16 + SlotId * 4;
            uint iValue = ReadUInt32(_InputBufferGunBtn_CaveAddress + Offset);
            iValue++;
            WriteBytes(_InputBufferGunBtn_CaveAddress + Offset, BitConverter.GetBytes(iValue));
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
                new GameOutput(OutputId.P1_Ammo),
                new GameOutput(OutputId.P2_Ammo),
                new AsyncGameOutput(OutputId.P1_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0),
                new AsyncGameOutput(OutputId.P2_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0),
                new GameOutput(OutputId.P1_Life),
                new GameOutput(OutputId.P2_Life),
                new AsyncGameOutput(OutputId.P1_Damaged, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_DAMAGED_DELAY), 100, 0),
                new AsyncGameOutput(OutputId.P2_Damaged, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_DAMAGED_DELAY), 100, 0)
            };
        }

        /// <summary>
        /// Update all Outputs values before sending them to MameHooker
        /// </summary>
        public override void UpdateOutputValues()
        {
            //Original Outputs
            SetOutputValue(OutputId.P1_LmpStart, GetLampValue(0x28));
            SetOutputValue(OutputId.P2_LmpStart, GetLampValue(0x29));

            //Custom Outputs
            for (uint i = 0; i < _GameConfig.PlayerCount; i++)
            {
                _Life[i] = 0;
                _Ammo[i] = 0;

                UInt32 PlayerStruct_Address = _P1_Struct_Address + (0x1E4 * i);

                //Check if the Player is currently playing the Zombie Mode (Other modes don't have damage, ammo, etc...)
                if (ReadByte(PlayerStruct_Address) == 1)
                {
                    //Player Playing ?
                    if (ReadByte(PlayerStruct_Address + 1) == 1)
                    {
                        _Ammo[i] = ReadInt32(PlayerStruct_Address + 0x68);
                        if (_Ammo[i] < 0)
                            _Ammo[i] = 0;

                        _Life[i] = ReadInt32(PlayerStruct_Address + 0x10);
                        if (_Life[i] < 0)
                            _Life[i] = 0;

                        if (ReadByte(_DamageStatus_CaveAddress + i) == 1)
                        {
                            SetOutputValue(OutputId.P1_Damaged + i, 1);
                            WriteByte(_DamageStatus_CaveAddress + i, 0);
                        }
                    }
                }
                else
                {
                    _Ammo[i] = ReadByte(_NormalMode_Ammo_Address + (0x20 * i));
                }

                //Reading our own flags for recoil and resetting them
                if (ReadByte(_RecoilStatus_CaveAddress + i) == 1)
                {
                    SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                    WriteByte(_RecoilStatus_CaveAddress + i, 0);
                }

                SetOutputValue(OutputId.P1_Ammo + i, _Ammo[i]);
                SetOutputValue(OutputId.P1_Life + i, _Life[i]);
            }
        }

        private int GetLampValue(int LampIndex)
        {
            UInt32 iValue = ReadUInt32(_Lamps_Base_Address + (uint)LampIndex * 4);
            float fValue = (float)iValue / 4095.0f * 100.0f;
            return (int)fValue;
        }

        #endregion
    }
}
