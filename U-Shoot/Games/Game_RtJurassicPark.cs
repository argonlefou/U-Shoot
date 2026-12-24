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
    public class Game_RtJurassicPark : BaseGame32
    {
        protected override bool PATCH_PEB_DEBUG_FLAG { get { return false; } }

        private const string JP_133_DESC = "Jurassic Park - 1.33";

        private const string ELFPATH_OPTION = "Game ELF [game]";
        private const string LOADEROPTIONS_OPTION = "LinuxLoader options";

        #region LOADER MEMORY ADDRESSES                
        //Check instruction for game loaded
        private UInt32 _GameLoaded_Check_Address = 0x08188F10;
        #endregion

        #region INPUTS MEMORY ADDRESSES    
        private UInt32 _P1_AxisX_Struct_Address = 0x08BAA700;
        private UInt32 _P1_AxisY_Struct_Address = 0x08BAA72C;
        private UInt32 _P2_AxisX_Struct_Address = 0x08B7F678;
        private UInt32 _P2_AxisY_Struct_Address = 0x08BAF6A4;
        private InjectionStruct32 _IoInputAnalogUpdate_InjectionStruct = new InjectionStruct32(0x08366105, 6);
        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _ReticleShowODR_Call_Address = 0x0819295A;
        private InjectionStruct32 _Lasers_InjectionStruct = new InjectionStruct32(0x0817FEF9, 6);
        private InjectionStruct32 _Damage_InjectionStruct = new InjectionStruct32(0x08174C73, 7);
        private InjectionStruct32 _Recoil01_InjectionStruct = new InjectionStruct32(0x081778C3, 6);
        private InjectionStruct32 _Recoil02_InjectionStruct = new InjectionStruct32(0x0817AB08, 8);
        private UInt32 _gGameRecord_Address = 0x08D1F720;
        private UInt32 _gLampsVal_Address = 0x08B4CF60;
        private UInt32 _PlayerWeapon_Address = 0x8D20560;
        private UInt32 _AmmoElectro_Address = 0x8D1F8A0;
        private UInt32 _AmmoShotGun_Address = 0x8B4BF64;
        private UInt32 _AmmoFreezeRay_Address = 0x8D1FAA8;
        private UInt32 _AmmoMinoGun_Address = 0x8B4BE44;

        //Custom Data
        private UInt32 _RecoilStatus_CaveAddress = 0;
        private UInt32 _DamageStatus_CaveAddress = 0;
        #endregion

        public Game_RtJurassicPark(GameConfig Config) : base(Config)
        {
            _KnownMd5Prints.Add(JP_133_DESC, "c62483935c2ea3c8387f33b3c8b89c6b");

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
                if (buffer.SequenceEqual(new byte[] { 0x83, 0xEC, 0x0C }))
                {
                    Logger.WriteLog(JP_133_DESC + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[JP_133_DESC];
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
            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        #endregion

        #region Outputs Hack

        protected override void Apply_OutputsMemoryHack()
        {
            Create_OutputsDataBank();
            _RecoilStatus_CaveAddress = OutputsDatabank_Address;
            _DamageStatus_CaveAddress = OutputsDatabank_Address + 4;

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

            //mov byte ptr [ebx+_DamageStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 83");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_DamageStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //mov [esp],00000000
            CaveMemory.Write_StrBytes("C7 04 24 00 00 00 00");

            //Inject it
            CaveMemory.InjectToAddress(_Damage_InjectionStruct, "Damage");
        }

        /// <summary>
        /// Intercept call for FFPulse() function to create our own flag
        /// Called when following weapon starts shooting :
        /// - Default Gun
        /// - Jeep Gun
        /// - Shotgun
        /// - FreezeGun
        /// - Minigun
        /// 
        /// Does not work for ElectroGun
        /// </summary>
        private void SetHack_Recoil1()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov eax,[esp+10]
            CaveMemory.Write_StrBytes("8B 44 24 10");
            //mov byte ptr [ebx+_DamageStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 80");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_RecoilStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //sub esp,00000330
            CaveMemory.Write_StrBytes("81 EC 30 03 00 00");

            //Inject it
            CaveMemory.InjectToAddress(_Recoil01_InjectionStruct, "FFPulse");
        }

        /// <summary>
        /// Intercept call for Start SHoot for ElectroGun
        /// </summary>
        private void SetHack_Recoil2()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov byte ptr [ebx+_DamageStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 83");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_RecoilStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //mov [esp+04],00000004
            CaveMemory.Write_StrBytes("C7 44 24 04 04 00 00 00");

            //Inject it
            CaveMemory.InjectToAddress(_Recoil02_InjectionStruct, "ElectroGun");
        }

        #endregion

        #region No Crosshair Hack

        protected override void Apply_NoCrosshairMemoryHack()
        {
            //Replacing call to mShowODR() for reticle object by a call to mHideODR()
            WriteBytes(_ReticleShowODR_Call_Address + 1, new byte[] { 0x11, 0x86 });
            //Codecave to remove Lasers
            SetHack_Lasers();

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Remove Laser aiming display
        /// </summary>
        private void SetHack_Lasers()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov [esp+20],00000000
            CaveMemory.Write_StrBytes("C7 44 24 20 00 00 00 00");
            //mov [esp+24],00000000
            CaveMemory.Write_StrBytes("C7 44 24 24 00 00 00 00");
            //mov eax,[ebx+00000228]
            CaveMemory.Write_StrBytes("8B 83 28 02 00 00");

            //Inject it
            CaveMemory.InjectToAddress(_Lasers_InjectionStruct, "Lasers");

            Logger.WriteLog("Adding Lasers Codecave at : 0x" + CaveMemory.CaveAddress.ToString("X8"));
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
                //float fX = (float)X / 1000.0f;
                //float fY = (float)Y / 1000.0f;

                //byte[] bufferX = BitConverter.GetBytes(fX);
                //byte[] bufferY = BitConverter.GetBytes(fY);

                //WriteBytes(_InputBufferAxes_CaveAddress + (uint)Id * 8, bufferX);
                //WriteBytes(_InputBufferAxes_CaveAddress + 4 + (uint)Id * 8, bufferY);
            }
        }

        protected override void PlayerController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            //if (e.Id != PlayerID.None)
            //{
            //    UInt32 PlayerIndex = (UInt32)e.Id;

            //    if (e.ButtonName.Equals("TRIGGER"))
            //    {
            //        UpdateButtonSlot(PlayerIndex, 0);
            //    }
            //    else if (e.ButtonName.Equals("PUMP"))
            //    {
            //        UpdateButtonSlot(PlayerIndex, 1);
            //    }
            //    else if (e.ButtonName.Equals("START"))
            //    {

            //    }
            //}
        }
        protected override void PlayerController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                //UInt32 PlayerIndex = (UInt32)e.Id;

                //if (e.ButtonName.Equals("TRIGGER"))
                //{
                //    UpdateButtonSlot(PlayerIndex, 0);
                //}
                //else if (e.ButtonName.Equals("PUMP"))
                //{
                //    UpdateButtonSlot(PlayerIndex, 1);
                //}
                //else if (e.ButtonName.Equals("START"))
                //{

                //}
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
                new GameOutput(OutputId.LmpDinoHead),
                new GameOutput(OutputId.LmpLogo),
                new GameOutput(OutputId.LmpDinoEyes),
                new GameOutput(OutputId.LmpRoof),
                new GameOutput(OutputId.LmpMarquee),
                new GameOutput(OutputId.LmpDash),
                new GameOutput(OutputId.LmpFoliage),
                new GameOutput(OutputId.P1_LmpGun_R),
                new GameOutput(OutputId.P1_LmpGun_G),
                new GameOutput(OutputId.P1_LmpGun_B),
                new GameOutput(OutputId.P2_LmpGun_R),
                new GameOutput(OutputId.P2_LmpGun_G),
                new GameOutput(OutputId.P2_LmpGun_B),
                new GameOutput(OutputId.LmpSeat_R),
                new GameOutput(OutputId.LmpSeat_G),
                new GameOutput(OutputId.LmpSeat_B),
                new GameOutput(OutputId.LmpBenchLogo),
                new GameOutput(OutputId.P1_LmpHolder),
                new GameOutput(OutputId.P2_LmpHolder),
                new GameOutput(OutputId.LmpSeatBase),
                new GameOutput(OutputId.LmpEstop),
                new GameOutput(OutputId.LmpCompressor),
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
            SetOutputValue(OutputId.P1_LmpStart, GetLampValueAsInt(0));
            SetOutputValue(OutputId.P2_LmpStart, GetLampValueAsInt(1));
            SetOutputValue(OutputId.LmpDinoHead, GetLampValueAsInt(2));
            SetOutputValue(OutputId.LmpLogo, GetLampValueAsInt(3));
            SetOutputValue(OutputId.LmpDinoEyes, GetLampValueAsInt(4));
            SetOutputValue(OutputId.LmpRoof, GetLampValueAsInt(5));
            SetOutputValue(OutputId.LmpMarquee, GetLampValueAsInt(6));
            SetOutputValue(OutputId.LmpDash, GetLampValueAsInt(7));
            SetOutputValue(OutputId.LmpFoliage, GetLampValueAsInt(8));
            SetOutputValue(OutputId.P1_LmpGun_R, GetLampValueAsInt(9));
            SetOutputValue(OutputId.P1_LmpGun_G, GetLampValueAsInt(10));
            SetOutputValue(OutputId.P1_LmpGun_B, GetLampValueAsInt(11));
            SetOutputValue(OutputId.P2_LmpGun_R, GetLampValueAsInt(12));
            SetOutputValue(OutputId.P2_LmpGun_G, GetLampValueAsInt(13));
            SetOutputValue(OutputId.P2_LmpGun_B, GetLampValueAsInt(14));
            SetOutputValue(OutputId.LmpSeat_R, GetLampValueAsInt(15));
            SetOutputValue(OutputId.LmpSeat_G, GetLampValueAsInt(16));
            SetOutputValue(OutputId.LmpSeat_B, GetLampValueAsInt(17));
            SetOutputValue(OutputId.LmpBenchLogo, GetLampValueAsInt(18));
            SetOutputValue(OutputId.P1_LmpHolder, GetLampValueAsInt(19));
            SetOutputValue(OutputId.P2_LmpHolder, GetLampValueAsInt(20));
            SetOutputValue(OutputId.LmpSeatBase, GetLampValueAsInt(21));
            SetOutputValue(OutputId.LmpEstop, GetLampValueAsInt(22));
            SetOutputValue(OutputId.LmpCompressor, GetLampValueAsInt(23));

            //Custom Outputs
            for (uint i = 0; i < _GameConfig.PlayerCount; i++)
            {
                _Life[i] = 0;
                _Ammo[i] = 0;

                if (GameFlow_Get_PlayerActive((int)i))
                {
                    switch (ReadByte(_PlayerWeapon_Address + (i * 4)))
                    {
                        //default Gun / Jeep Gun
                        case 0:
                            {
                                _Ammo[i] = 99;
                            }
                            break;
                        //Electro Gun
                        case 4:
                            {
                                _Ammo[i] = (int)ReadPtr(_AmmoElectro_Address + (i * 4));
                            }
                            break;
                        //Shotgun
                        case 6:
                            {
                                _Ammo[i] = (int)ReadPtr(_AmmoShotGun_Address + (i * 36));
                            }
                            break;
                        //FreezeRay
                        case 7:
                            {
                                _Ammo[i] = (int)ReadPtr(_AmmoFreezeRay_Address + (i * 4));
                            }
                            break;
                        //Minigun
                        case 8:
                            {
                                _Ammo[i] = (int)ReadPtr(_AmmoMinoGun_Address + (i * 48));
                            }
                            break;
                    }

                    UInt32 PlayerRecord_Address = GameFlow_Get_PlayerRecord((int)i);
                    if (PlayerRecord_Address != 0)
                    {
                        _Life[i] = (int)BitConverter.ToSingle(ReadBytes(PlayerRecord_Address + 0xC, 4), 0);
                    }

                    //[Damaged] custom Output
                    if (ReadByte(_DamageStatus_CaveAddress + i) == 1)
                    {
                        SetOutputValue(OutputId.P1_Damaged + i, 1);
                        WriteByte(_DamageStatus_CaveAddress + i, 0x00);
                    }

                    //[Recoil] custom Output
                    if (ReadByte(_RecoilStatus_CaveAddress + i) == 1)
                    {
                        SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                        WriteByte(_RecoilStatus_CaveAddress + i, 0x00);
                    }
                }

                SetOutputValue(OutputId.P1_Ammo + i, _Ammo[i]);
                SetOutputValue(OutputId.P2_Ammo + i, _Ammo[i]);
            }
        }

        private int GetLampValueAsInt(int LmpId)
        {
            float fLmpValue = ReadFloat(_gLampsVal_Address + (uint)(4 * LmpId));
            int iLmpValue = (int)(fLmpValue * 100);
            return iLmpValue;
        }

        /// <summary>
        /// Redoing the original function in order to get the pointer struct info for a player
        /// The game initially stores data in a chained list, meaning that the first player ti enter the game is in the first item, etc....
        /// So item 0 can be either P1 or P2, and we can't just read a byte to know
        /// </summary>
        /// <param name="PlayerId"></param>
        private UInt32 GameFlow_Get_PlayerRecord(int PlayerId)
        {
            UInt32 Buffer1 = ReadPtr(_gGameRecord_Address);
            UInt32 Buffer2 = 0;

            if (Buffer1 != 0)
            {
                while (true)
                {
                    Buffer2 = ReadPtr(Buffer1 + 0x8);
                    if ((int)ReadByte(Buffer2) == PlayerId)
                    {
                        if (ReadByte(Buffer2 + 0x10) != 0)
                            break;
                    }
                    Buffer1 = ReadPtr(Buffer1);
                    if (Buffer1 == 0)
                        return 0;
                }
                return Buffer2;
            }
            else
            {
                return 0;
            }
        }

        /// <summary>
        /// Redoing the original function in order to know if a player is playing
        /// The game initially stores data in a chained list, meaning that the first player ti enter the game is in the first item, etc....
        /// So item 0 can be either P1 or P2, and we can't just read a byte to know
        /// </summary>
        /// <param name="PlayerId"></param>
        private bool GameFlow_Get_PlayerActive(int PlayerId)
        {
            UInt32 Buffer1 = ReadPtr(_gGameRecord_Address);
            UInt32 Buffer2 = 0;

            if (Buffer1 != 0)
            {
                while (true)
                {
                    Buffer2 = ReadPtr(Buffer1 + 0x8);
                    if ((int)ReadByte(Buffer2) == PlayerId)
                    {
                        if (ReadByte(Buffer2 + 0x10) != 0)
                            break;
                    }
                    Buffer1 = ReadPtr(Buffer1);
                    if (Buffer1 == 0)
                        return false;
                }
                return true;
            }
            else
            {
                return false;
            }
        }


        #endregion
    }
}
