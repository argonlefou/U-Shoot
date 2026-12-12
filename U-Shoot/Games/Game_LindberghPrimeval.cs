using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UsCore.Config;
using UsCore.Launcher;
using UsCore.Logging;
using UsCore.MameOutput;
using UsCore.Memory;
using UsCore.VirtualControllers;

namespace U_Shoot.Games
{
    public class Game_LindberghPrimeval : BaseGame32
    {
        protected override bool PATCH_PEB_DEBUG_FLAG { get { return false; } }

        private const string PRIMEVAL_DESC = "Primeval Hunt (SBPP) (Rev. A)";

        private const string ELFPATH_OPTION = "Game ELF [main.exe]";
        private const string LOADEROPTIONS_OPTION = "LinuxLoader options";
        private const string TESTMENU_OPTION = "TEST Menu";
        private const string SCREENMODE_OPTION = "Screen Mode";

        #region LOADER MEMORY ADDRESSES                
        //Check instruction for game loaded
        private UInt32 _RomLoaded_Check_Address = 0x08143E2D;
        #endregion

        #region INPUTS MEMORY ADDRESSES    
        private UInt32 _TouchScreen_Calibration_Patch_Address = 0x0807DD92;
        //private UInt32 _TouchScreen_Touched_Patch_Address = 0x807DC41;
        private UInt32 _TouchScreen_SerialEventTimer_Address = 0x0A851558;
        private UInt32 _TouchScreen_SerialTouched_Address = 0x0A85155C;
        private UInt32 _TouchScreen_SerialY_Address = 0x0A85155E;
        private UInt32 _TouchScreen_SerialX_Address = 0x0A851560;
        private UInt32 _GunCalibration_Patch_Address = 0x0805497A;
        private InjectionStruct32 _JvsRawAxes_InjectionStruct = new InjectionStruct32(0x0814406E, 7);
        private InjectionStruct32 _Buttons_InjectionStruct = new InjectionStruct32(0x08143E2D, 7);
        private InjectionStruct32 _Coins_InjectionStruct = new InjectionStruct32(0x08143F57, 7);

        //Custom Data
        private UInt32 _JvsRawAxes_CaveAddress;
        private UInt32 _Buttons_CaveAddress;
        private UInt32 _Coins_CaveAddress;
        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _Lamps_Address = 0x0884C6C1;
        private UInt32 _PlayerStruct_Base_Address = 0x081FD250;
        private UInt32 _Credits_Address = 0x0A96C2A0;
        private InjectionStruct32 _Recoil_InjectionStruct = new InjectionStruct32(0x080936D7, 8);
        private InjectionStruct32 _Ammo_InjectionStruct = new InjectionStruct32(0x08093F66, 6);

        //Custom Data
        private UInt32 _Recoil_CaveAddress;
        private UInt32 _Ammo_CaveAddress;
        #endregion

        private int[] _Weapon;
        private int[] _LastWeapon;

        private Int16 _TouchScreen_X = 0;
        private Int16 _TouchScreen_Y = 0;

        public Game_LindberghPrimeval(GameConfig Config) : base(Config)
        {
            _Weapon = new int[_GameConfig.PlayerCount];
            _LastWeapon = new int[_GameConfig.PlayerCount];

            string sLoaderOptions = _GameConfig.GetStringOption(LOADEROPTIONS_OPTION);
            if (_GameConfig.GetBoolOption(TESTMENU_OPTION))
                sLoaderOptions = "-t " + sLoaderOptions;

            _GameLauncher.Set_CmdLine_Args("\"" + _GameConfig.GetStringOption(ELFPATH_OPTION) + "\" " + sLoaderOptions);

            _KnownMd5Prints.Add(PRIMEVAL_DESC, "dd4c079c751fe390a321d6416d72e6a4");

            if (_GameConfig.HideConsole)
            {
                _GameLauncher.RedirectOutputsToNull = true;
                _GameLauncher.CreateNoWindow = true;
            }
        }

        protected override void ProcessTimerTick_Unhooked_CheckProc()
        {
            try
            {
                //To make sure LinuxLoader has loaded the rom entirely, we're looking for some random instruction to be present in memory before starting                            
                //And this instruction is also helping us detecting whether the game file is SBQL or SBSS binary, to call the corresponding hack
                byte[] buffer = ReadBytes(_RomLoaded_Check_Address, 3);
                if (buffer.SequenceEqual(new byte[] { 0x8D, 0x84, 0x16 }))
                {
                    Logger.WriteLog(PRIMEVAL_DESC + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[PRIMEVAL_DESC];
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

        #region Debugger Events

        #region EXCEPTION_DEBUG_EVENT

        protected override void ExceptionEvent(object sender, x86_x64_Debugger.ExceptionDebugEventArgs e)
        {
            //No need to to anything here, U-Shoot will have to wait for the ROM to be loaded in memory to apply Memory Hacks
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
                    double dMaxX = 255.0;
                    double dMaxY = 255.0;
                    double dRangeX = dMaxX - dMinX + 1;
                    double dRangeY = dMaxY - dMinY + 1;

                    //Touch Screen coordinates : [0 - 4096]
                    double TouchScreen_Axis_Range = 4096.0;

                    //Mode 1 : No Touch screen displayed. 
                    //This is the easiest one : window is only main screen, usual calculation
                    if (String.Equals(_GameConfig.GetStringOption(SCREENMODE_OPTION), "Mode 1", StringComparison.OrdinalIgnoreCase))
                    {
                        PlayerController.Computed_X = Convert.ToInt32(Math.Round(dRangeX * PlayerController.Computed_X / TotalResX));
                        PlayerController.Computed_Y = Convert.ToInt32(Math.Round(dRangeY * PlayerController.Computed_Y / TotalResY));

                        _TouchScreen_X = Convert.ToInt16(Math.Round(TouchScreen_Axis_Range * PlayerController.Computed_X / dRangeX));
                        _TouchScreen_Y = Convert.ToInt16(Math.Round(TouchScreen_Axis_Range * (1.0 - PlayerController.Computed_Y / dRangeY)));
                    }
                    else
                    {
                        int pX = PlayerController.Computed_X;
                        int pY = PlayerController.Computed_Y;

                        double MainScreenWidth = 0.0;
                        double MainScreenHeight = 0.0;
                        double TouchScreenWidth = 0.0;
                        double TouchScreenHeight = 0.0;
                        double TopBorder = 0.0;

                        //Mode 2 : Side by Side screens, both equals in size and black bars on top and bottom
                        if (String.Equals(_GameConfig.GetStringOption(SCREENMODE_OPTION), "Mode 2", StringComparison.OrdinalIgnoreCase))
                        {                            
                            //Main screen has a 4:3 display, Width based on the display (Both screen are equals, split display)
                            MainScreenWidth = TotalResX / 2.0;
                            MainScreenHeight = MainScreenWidth * 3 / 4;
                            TouchScreenWidth = MainScreenWidth;
                            TouchScreenHeight = MainScreenHeight;
                            //Black borders are the same for both screens
                            TopBorder = (TotalResY - MainScreenHeight) / 2.0;

                            //For the Main Screen : 
                            //X will be computed based on the Main Screen width
                            //Y will need a translation to the top because of the black bars
                            PlayerController.Computed_X = Convert.ToInt16(Math.Round(dRangeX * PlayerController.Computed_X / MainScreenWidth));
                            pY = pY - (int)TopBorder;
                            PlayerController.Computed_Y = Convert.ToInt16(Math.Round(dRangeY * pY / MainScreenHeight));

                            //For the Touch Screen : same calculat
                            //X Axis will need a translation to the left
                            //Y will need a translation to the top because of the black bars
                            pX = pX - (int)MainScreenWidth;
                            _TouchScreen_X = Convert.ToInt16(Math.Round(TouchScreen_Axis_Range * pX / TouchScreenWidth));
                            _TouchScreen_Y = Convert.ToInt16(Math.Round(TouchScreen_Axis_Range * (1.0 - pY / TouchScreenHeight)));
                        }

                        //Mode 3 : Side by Side screens, main screen with full height and TouchScreen smaller size
                        else if (String.Equals(_GameConfig.GetStringOption(SCREENMODE_OPTION), "Mode 3", StringComparison.OrdinalIgnoreCase))
                        {
                            //Main screen has a 4:3 display, calculating Width based on Height value (full height is used)
                            //Touch screen is a bit smaller and use the remaining screen width
                            MainScreenWidth = TotalResY * 4.0 / 3.0;
                            MainScreenHeight = TotalResY;
                            TouchScreenWidth = TotalResX - MainScreenWidth;
                            TouchScreenHeight = TouchScreenWidth * 3 / 4;
                            //Top Border is only used for Touch Screen
                            TopBorder = (TotalResY - TouchScreenHeight) / 2.0;

                            //For the Main Screen : 
                            //X will be computed based on the Main Screen width
                            //Y is normal
                            PlayerController.Computed_X = Convert.ToInt16(Math.Round(dRangeX * PlayerController.Computed_X / MainScreenWidth));
                            PlayerController.Computed_Y = Convert.ToInt16(Math.Round(dRangeY * PlayerController.Computed_Y / MainScreenHeight));

                            //For the Touch Screen : same calculat
                            //X Axis will need a translation to the left
                            //Y will need a translation to the top because of the black bars
                            pX = pX - (int)MainScreenWidth;
                            _TouchScreen_X = Convert.ToInt16(Math.Round(TouchScreen_Axis_Range * pX / TouchScreenWidth));
                            pY = pY - (int)TopBorder;
                            _TouchScreen_Y = Convert.ToInt16(Math.Round(TouchScreen_Axis_Range * (1.0 - pY / TouchScreenHeight)));
                        }
                    }

                    if (PlayerController.Computed_X < (int)dMinX)
                        PlayerController.Computed_X = (int)dMinX;
                    if (PlayerController.Computed_Y < (int)dMinY)
                        PlayerController.Computed_Y = (int)dMinY;
                    if (PlayerController.Computed_X > (int)dMaxX)
                        PlayerController.Computed_X = (int)dMaxX;
                    if (PlayerController.Computed_Y > (int)dMaxY)
                        PlayerController.Computed_Y = (int)dMaxY;

                    if (_TouchScreen_X < 0)
                        _TouchScreen_X = 0;
                    if (_TouchScreen_Y < 0)
                        _TouchScreen_Y = 0;
                    if (_TouchScreen_X > 4095)
                        _TouchScreen_X = 4095;
                    if (_TouchScreen_Y > 4095)
                        _TouchScreen_Y = 4095;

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

        #region Inputs Hack

        protected override void Apply_InputsMemoryHack()
        {
            Create_InputsDataBank();
            _JvsRawAxes_CaveAddress = InputsDatabank_Address;
            _Buttons_CaveAddress = InputsDatabank_Address + 0x20;
            _Coins_CaveAddress = InputsDatabank_Address + 0x28;

            SetHack_JvsRawAxes();
            SetHack_Buttons();
            SetHack_Coins();

            //Forcing the game to jump over the TouchScreen calibration data (and use default formula)
            WriteBytes(_TouchScreen_Calibration_Patch_Address, new byte[] { 0xE9, 0x53, 0x01, 0x00, 0x00, 0x90 });

            //Forcing the game to jump over the Gun calibration data (and use default formula)
            WriteBytes(_GunCalibration_Patch_Address, new byte[] { 0xE9, 0x36, 0x02, 0x00, 0x00, 0x90 });

            //Forcing the game to not disable the Touched event (looks like it stopping it after 10 frames ?)
            //WriteBytes(_TouchScreen_Touched_Patch_Address, new byte[] { 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 });

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// At the end of amJvspAckAnalogInput(), replacing Axis value before memory copy
        /// </summary>
        private void SetHack_JvsRawAxes()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //lea ecx,[ebx-10]
            CaveMemory.Write_StrBytes("8D 4B F0");
            //movzx ecx,word ptr [ecx+_Axes_CaveAddress]
            CaveMemory.Write_StrBytes("0F B6 89");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_JvsRawAxes_CaveAddress));
            //lea ebx,[ebx+esi+00000102]
            CaveMemory.Write_StrBytes("8D 9C 33 02 01 00 00");
            //mov [ebx],cx
            CaveMemory.Write_StrBytes("66 89 0B");

            //Inject it
            CaveMemory.InjectToAddress(_JvsRawAxes_InjectionStruct, "Axes");
        }
        
        /// <summary>
        /// At the end of amJvspAckSwInput(), overriding buttons bytes before memory copy
        /// TEST byte (EBX = 5) is one-byte copy
        /// Other data is 2-bytes copy
        /// </summary>
        private void SetHack_Buttons()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //lea eax,[esi+edx+00000102]
            CaveMemory.Write_StrBytes("8D 84 16 02 01 00 00");

            //cmp esi,05
            CaveMemory.Write_StrBytes("83 FE 05");
            //je TestByte
            CaveMemory.Write_StrBytes("74 0A");
            //movzx ecx,word ptr [esi+_Buttons_CaveAddress]
            CaveMemory.Write_StrBytes("0F B7 8E");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Buttons_CaveAddress));
            //mov [eax],cx
            CaveMemory.Write_StrBytes("66 89 08");
            //TestByte:
            //movzx ecx,byte ptr [esi+_Buttons_CaveAddress]
            CaveMemory.Write_StrBytes("0F B6 8E");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Buttons_CaveAddress));
            //mov [eax],cl
            CaveMemory.Write_StrBytes("88 08");

            //Inject it
            CaveMemory.InjectToAddress(_Buttons_InjectionStruct, "Buttons");
        }

        /// <summary>
        /// At the end of amJvspAckCoinInput(), overriding COIN value bytes before memory copy
        /// </summary>
        private void SetHack_Coins()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //lea ecx,[eax-0B]
            CaveMemory.Write_StrBytes("8D 48 F5");
            //add ecx,_Coins_CaveAddress
            CaveMemory.Write_StrBytes("81 C1");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Coins_CaveAddress));
            //movzx ecx,word ptr [ecx]
            CaveMemory.Write_StrBytes("0F B7 09");
            //lea eax,[eax+edi+00000102]
            CaveMemory.Write_StrBytes("8D 84 38 02 01 00 00");
            //mov [eax],cx
            CaveMemory.Write_StrBytes("66 89 08");

            //Inject it
            CaveMemory.InjectToAddress(_Coins_InjectionStruct, "Coins");
        }

        #endregion

        #region Outputs Hack

        protected override void Apply_OutputsMemoryHack()
        {
            Create_OutputsDataBank();
            _Recoil_CaveAddress = OutputsDatabank_Address;
            _Ammo_CaveAddress = OutputsDatabank_Address + 4;

            SetHack_Recoil();
            SetHack_Ammo();

            Logger.WriteLog("Outputs Memory Hack complete !");
            Logger.WriteLog("-");
        }

        /// <summary>
        /// Intercepting instruction to decrease ammo on shoot
        /// </summary>
        private void SetHack_Recoil()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov byte ptr [ebx+_Recoil_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 83");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Recoil_CaveAddress));
            CaveMemory.Write_StrBytes("01");

            //sub dword ptr [edx+10],01
            CaveMemory.Write_StrBytes("83 6A 10 01");
            //sub dword ptr [edx+18],01
            CaveMemory.Write_StrBytes("83 6A 18 01");

            //Inject it
            CaveMemory.InjectToAddress(_Recoil_InjectionStruct, "Recoil");          
        }

        /// <summary>
        /// Total ammo is computed using 2 values (ammo in weapon + stock = total), just intercepting final value
        /// </summary>
        private void SetHack_Ammo()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //add eax,[edx+000001C4]
            CaveMemory.Write_StrBytes("03 82 C4 01 00 00");

            //mov edx,_Ammo_CaveAddress
            CaveMemory.Write_StrBytes("BA");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_Ammo_CaveAddress));
            //add edx,ebx
            CaveMemory.Write_StrBytes("01 DA");
            //mov [edx],al
            CaveMemory.Write_StrBytes("88 02");

            //Inject it
            CaveMemory.InjectToAddress(_Ammo_InjectionStruct, "Ammo");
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
            else if (e.ButtonName.Equals("COIN MECH. 1"))
            {
                byte bCoinValue = ReadByte(_Coins_CaveAddress + 1);
                WriteByte(_Coins_CaveAddress + 1, (byte)(bCoinValue + 1));
            }
            else if (e.ButtonName.Equals("COIN MECH. 2"))
            {
                byte bCoinValue = ReadByte(_Coins_CaveAddress + 3);
                WriteByte(_Coins_CaveAddress + 3, (byte)(bCoinValue + 1));
            }
            else if (e.ButtonName.Equals("SERVICE"))
            {
                Apply_OR_ByteMask(_Buttons_CaveAddress + 6, 0x40);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                Apply_OR_ByteMask(_Buttons_CaveAddress + 5, 0x80);
            }
            else if (e.ButtonName.Equals("TOUCH SCREEN"))
            {
                //Checking the coordinates if the TOUCH SCREEN input is the same as the TRIGGER
                //That way it will not be triggered when shooting outside of the Touch Screen canvas
                if (_TouchScreen_X > 0 && _TouchScreen_X < 4095 && _TouchScreen_Y > 0 && _TouchScreen_Y < 4095)
                {
                    Apply_OR_ByteMask(_TouchScreen_SerialTouched_Address, 0x01);

                    //Resetting the event to 0 so that the game can read the input data for 10 frames
                    WriteBytes(_TouchScreen_SerialEventTimer_Address, BitConverter.GetBytes(0));
                }
            }
        }

        protected override void GameController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.ButtonName.Equals("SERVICE"))
            {
                Apply_AND_ByteMask(_Buttons_CaveAddress + 6, 0xBF);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                Apply_AND_ByteMask(_Buttons_CaveAddress + 5, 0x7F);
            }
            else if (e.ButtonName.Equals("TOUCH SCREEN"))
            {
                Apply_AND_ByteMask(_TouchScreen_SerialTouched_Address, 0xFE);
            }
        }

        protected override void UpdateAxis(PlayerID Id, int X, int Y)
        {
            if (Id != PlayerID.None)
            {
                //First channels of analog inputs in JVS are RawPosition (0x00-0xFF) for each players (Bytes 0-7)
                WriteByte(_JvsRawAxes_CaveAddress + ((uint)Id * 4), (byte)X);
                WriteByte(_JvsRawAxes_CaveAddress + 2 + ((uint)Id * 4), (byte)Y);

                //TouchScreen data
                WriteBytes(_TouchScreen_SerialX_Address, BitConverter.GetBytes(_TouchScreen_X));
                WriteBytes(_TouchScreen_SerialY_Address, BitConverter.GetBytes(_TouchScreen_Y));
            }
        }

        protected override void PlayerController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("TRIGGER"))
                {
                    //Checking the coordinates to disable the shoot if the player is aiming at the top/bottom black bars, or at the touch screen
                    int pX = ((VirtualPlayerController)sender).Computed_X;
                    int pY = ((VirtualPlayerController)sender).Computed_Y;
                    if (pX < 255 && pY > 0 && pY < 255)
                        Apply_OR_ByteMask(_Buttons_CaveAddress + 6 + (PlayerIndex * 2), 0x02);
                }
                if (e.ButtonName.Equals("RELOAD"))
                {
                    //0x01 : OUT OF SCREEN
                    //0x02 : TRIGGER
                    Apply_OR_ByteMask(_Buttons_CaveAddress + 6 + (PlayerIndex * 2), 0x03);
                }
                if (e.ButtonName.Equals("PUMP"))
                {
                    Apply_OR_ByteMask(_Buttons_CaveAddress + 7 + (PlayerIndex * 2), 0x80);
                }
                else if (e.ButtonName.Equals("START"))
                {
                    Apply_OR_ByteMask(_Buttons_CaveAddress + 6 + (PlayerIndex * 2), 0x80);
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
                    Apply_AND_ByteMask(_Buttons_CaveAddress + 6 + (PlayerIndex * 2), 0xFD);
                }
                if (e.ButtonName.Equals("RELOAD"))
                {
                    Apply_AND_ByteMask(_Buttons_CaveAddress + 6 + (PlayerIndex * 2), 0xFC);
                }
                if (e.ButtonName.Equals("PUMP"))
                {
                    Apply_AND_ByteMask(_Buttons_CaveAddress + 7 + (PlayerIndex * 2), 0x7F);
                }
                else if (e.ButtonName.Equals("START"))
                {
                    Apply_AND_ByteMask(_Buttons_CaveAddress + 6 + (PlayerIndex * 2), 0x7F);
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
                new AsyncGameOutput(OutputId.P2_Damaged, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_DAMAGED_DELAY), 100, 0),
                new GameOutput(OutputId.Credits)
            };
        }

        /// <summary>
        /// Update all Outputs values before sending them to MameHooker
        /// </summary>
        public override void UpdateOutputValues()
        {
            //Original Outputs
            SetOutputValue(OutputId.P1_LmpStart, ReadByte(_Lamps_Address) >> 7 & 0x01);
            SetOutputValue(OutputId.P2_LmpStart, ReadByte(_Lamps_Address) >> 4 & 0x01);

            ////Custom Outputs
            for (uint i = 0; i < _GameConfig.PlayerCount; i++)
            {
                _Life[i] = 0;
                _Ammo[i] = 0;
                _Weapon[i] = 0;

                UInt32 PlayerStruct_Address = _PlayerStruct_Base_Address + (i * 0xCC0);
                //PlayerStatus:
                //0: Standby
                //2,3: Game
                //4: Continue
                //5: Game Over / Screen Name
                //6: Game Over
                int PlayerStatus = ReadByte(PlayerStruct_Address + 0x54);
                if (PlayerStatus == 2 || PlayerStatus == 3)
                {
                    _Life[i] = ReadByte(PlayerStruct_Address + 0x08);
                    _Weapon[i] = ReadByte(PlayerStruct_Address + 0x52);
                    _Ammo[i] = ReadByte(_Ammo_CaveAddress + i);

                    //[Damaged] custom Output                
                    if (_Life[i] < _LastLife[i])
                        SetOutputValue(OutputId.P1_Damaged + i, 1);

                    //[Recoil] custom Output
                    if (ReadByte(_Recoil_CaveAddress + i) == 1)
                        SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                }

                _LastLife[i] = _Life[i];
                _LastAmmo[i] = _Ammo[i];
                WriteByte(_Recoil_CaveAddress + i, 0);

                SetOutputValue(OutputId.P1_Life + i, _Life[i]);
                SetOutputValue(OutputId.P1_Ammo + i, _Ammo[i]);
            }

            SetOutputValue(OutputId.Credits, ReadByte(_Credits_Address));
        }

        #endregion
    }
}
