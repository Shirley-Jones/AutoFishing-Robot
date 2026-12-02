namespace Auto_Fishing
{
    partial class Main
    {
        /// <summary>
        /// 必需的设计器变量。
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// 清理所有正在使用的资源。
        /// </summary>
        /// <param name="disposing">如果应释放托管资源，为 true；否则为 false。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows 窗体设计器生成的代码

        /// <summary>
        /// 设计器支持所需的方法 - 不要修改
        /// 使用代码编辑器修改此方法的内容。
        /// </summary>
        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(Main));
            this.Selecting_process = new System.Windows.Forms.ComboBox();
            this.label1 = new System.Windows.Forms.Label();
            this.Start_button = new System.Windows.Forms.Button();
            this.label2 = new System.Windows.Forms.Label();
            this.label3 = new System.Windows.Forms.Label();
            this.Character_Info_1 = new System.Windows.Forms.Label();
            this.Character_Info_2 = new System.Windows.Forms.Label();
            this.Character_Coordinates = new System.Windows.Forms.Label();
            this.Object_Base_Text = new System.Windows.Forms.Label();
            this.Descriptor_Base_Text = new System.Windows.Forms.Label();
            this.label9 = new System.Windows.Forms.Label();
            this.Runtime = new System.Windows.Forms.Label();
            this.Object_Base = new System.Windows.Forms.Label();
            this.Descriptor_Base = new System.Windows.Forms.Label();
            this.Save_configuration = new System.Windows.Forms.Button();
            this.Destroy_list = new System.Windows.Forms.TextBox();
            this.ScriptStatus_Label = new System.Windows.Forms.Label();
            this.system_logs = new System.Windows.Forms.TextBox();
            this.Top_window = new System.Windows.Forms.CheckBox();
            this.label4 = new System.Windows.Forms.Label();
            this.SuspendLayout();
            // 
            // Selecting_process
            // 
            this.Selecting_process.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.Selecting_process.FormattingEnabled = true;
            this.Selecting_process.Location = new System.Drawing.Point(13, 34);
            this.Selecting_process.Margin = new System.Windows.Forms.Padding(4);
            this.Selecting_process.Name = "Selecting_process";
            this.Selecting_process.Size = new System.Drawing.Size(210, 25);
            this.Selecting_process.TabIndex = 0;
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Font = new System.Drawing.Font("微软雅黑", 12F);
            this.label1.Location = new System.Drawing.Point(9, 9);
            this.label1.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(90, 21);
            this.label1.TabIndex = 1;
            this.label1.Text = "请选择进程";
            // 
            // Start_button
            // 
            this.Start_button.Font = new System.Drawing.Font("微软雅黑", 15F);
            this.Start_button.Location = new System.Drawing.Point(13, 170);
            this.Start_button.Margin = new System.Windows.Forms.Padding(4);
            this.Start_button.Name = "Start_button";
            this.Start_button.Size = new System.Drawing.Size(147, 88);
            this.Start_button.TabIndex = 2;
            this.Start_button.Text = "开始/F7";
            this.Start_button.UseVisualStyleBackColor = true;
            this.Start_button.Click += new System.EventHandler(this.Start_button_Click);
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Font = new System.Drawing.Font("微软雅黑", 12F);
            this.label2.Location = new System.Drawing.Point(360, 128);
            this.label2.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(228, 21);
            this.label2.TabIndex = 5;
            this.label2.Text = "摧毁名单(请使用英文逗号分隔)";
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.Font = new System.Drawing.Font("微软雅黑", 12F);
            this.label3.Location = new System.Drawing.Point(360, 9);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(74, 21);
            this.label3.TabIndex = 7;
            this.label3.Text = "角色信息";
            // 
            // Character_Info_1
            // 
            this.Character_Info_1.AutoSize = true;
            this.Character_Info_1.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.Character_Info_1.Location = new System.Drawing.Point(361, 64);
            this.Character_Info_1.Name = "Character_Info_1";
            this.Character_Info_1.Size = new System.Drawing.Size(53, 17);
            this.Character_Info_1.TabIndex = 8;
            this.Character_Info_1.Text = "加载中...";
            // 
            // Character_Info_2
            // 
            this.Character_Info_2.AutoSize = true;
            this.Character_Info_2.Location = new System.Drawing.Point(361, 84);
            this.Character_Info_2.Name = "Character_Info_2";
            this.Character_Info_2.Size = new System.Drawing.Size(53, 17);
            this.Character_Info_2.TabIndex = 9;
            this.Character_Info_2.Text = "加载中...";
            // 
            // Character_Coordinates
            // 
            this.Character_Coordinates.AutoSize = true;
            this.Character_Coordinates.Location = new System.Drawing.Point(361, 104);
            this.Character_Coordinates.Name = "Character_Coordinates";
            this.Character_Coordinates.Size = new System.Drawing.Size(53, 17);
            this.Character_Coordinates.TabIndex = 11;
            this.Character_Coordinates.Text = "加载中...";
            // 
            // Object_Base_Text
            // 
            this.Object_Base_Text.AutoSize = true;
            this.Object_Base_Text.Location = new System.Drawing.Point(361, 42);
            this.Object_Base_Text.Name = "Object_Base_Text";
            this.Object_Base_Text.Size = new System.Drawing.Size(63, 17);
            this.Object_Base_Text.TabIndex = 12;
            this.Object_Base_Text.Text = "对象基址: ";
            // 
            // Descriptor_Base_Text
            // 
            this.Descriptor_Base_Text.AutoSize = true;
            this.Descriptor_Base_Text.Location = new System.Drawing.Point(542, 42);
            this.Descriptor_Base_Text.Name = "Descriptor_Base_Text";
            this.Descriptor_Base_Text.Size = new System.Drawing.Size(63, 17);
            this.Descriptor_Base_Text.TabIndex = 13;
            this.Descriptor_Base_Text.Text = "属性基址: ";
            // 
            // label9
            // 
            this.label9.AutoSize = true;
            this.label9.Font = new System.Drawing.Font("微软雅黑", 12F);
            this.label9.Location = new System.Drawing.Point(14, 285);
            this.label9.Name = "label9";
            this.label9.Size = new System.Drawing.Size(74, 21);
            this.label9.TabIndex = 14;
            this.label9.Text = "实时日志";
            // 
            // Runtime
            // 
            this.Runtime.AutoSize = true;
            this.Runtime.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.Runtime.Location = new System.Drawing.Point(19, 149);
            this.Runtime.Name = "Runtime";
            this.Runtime.Size = new System.Drawing.Size(111, 17);
            this.Runtime.TabIndex = 17;
            this.Runtime.Text = "运行时间: 00:00:00";
            // 
            // Object_Base
            // 
            this.Object_Base.AutoSize = true;
            this.Object_Base.Location = new System.Drawing.Point(421, 42);
            this.Object_Base.Name = "Object_Base";
            this.Object_Base.Size = new System.Drawing.Size(53, 17);
            this.Object_Base.TabIndex = 18;
            this.Object_Base.Text = "加载中...";
            // 
            // Descriptor_Base
            // 
            this.Descriptor_Base.AutoSize = true;
            this.Descriptor_Base.Location = new System.Drawing.Point(602, 42);
            this.Descriptor_Base.Name = "Descriptor_Base";
            this.Descriptor_Base.Size = new System.Drawing.Size(53, 17);
            this.Descriptor_Base.TabIndex = 19;
            this.Descriptor_Base.Text = "加载中...";
            // 
            // Save_configuration
            // 
            this.Save_configuration.Location = new System.Drawing.Point(364, 262);
            this.Save_configuration.Name = "Save_configuration";
            this.Save_configuration.Size = new System.Drawing.Size(86, 33);
            this.Save_configuration.TabIndex = 20;
            this.Save_configuration.Text = "保存配置";
            this.Save_configuration.UseVisualStyleBackColor = true;
            this.Save_configuration.Click += new System.EventHandler(this.Save_configuration_Click);
            // 
            // Destroy_list
            // 
            this.Destroy_list.Location = new System.Drawing.Point(364, 152);
            this.Destroy_list.Multiline = true;
            this.Destroy_list.Name = "Destroy_list";
            this.Destroy_list.Size = new System.Drawing.Size(336, 106);
            this.Destroy_list.TabIndex = 21;
            // 
            // ScriptStatus_Label
            // 
            this.ScriptStatus_Label.AutoSize = true;
            this.ScriptStatus_Label.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.ScriptStatus_Label.Location = new System.Drawing.Point(79, 128);
            this.ScriptStatus_Label.Name = "ScriptStatus_Label";
            this.ScriptStatus_Label.Size = new System.Drawing.Size(44, 17);
            this.ScriptStatus_Label.TabIndex = 23;
            this.ScriptStatus_Label.Text = "已停止";
            // 
            // system_logs
            // 
            this.system_logs.Location = new System.Drawing.Point(18, 309);
            this.system_logs.Multiline = true;
            this.system_logs.Name = "system_logs";
            this.system_logs.ReadOnly = true;
            this.system_logs.Size = new System.Drawing.Size(682, 174);
            this.system_logs.TabIndex = 24;
            this.system_logs.TabStop = false;
            // 
            // Top_window
            // 
            this.Top_window.AutoSize = true;
            this.Top_window.Location = new System.Drawing.Point(169, 145);
            this.Top_window.Name = "Top_window";
            this.Top_window.Size = new System.Drawing.Size(75, 21);
            this.Top_window.TabIndex = 25;
            this.Top_window.Text = "窗口置顶";
            this.Top_window.UseVisualStyleBackColor = true;
            this.Top_window.CheckedChanged += new System.EventHandler(this.Top_window_CheckedChanged);
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.Location = new System.Drawing.Point(19, 128);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(63, 17);
            this.label4.TabIndex = 26;
            this.label4.Text = "当前状态: ";
            // 
            // Main
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 17F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(714, 496);
            this.Controls.Add(this.label4);
            this.Controls.Add(this.Top_window);
            this.Controls.Add(this.system_logs);
            this.Controls.Add(this.ScriptStatus_Label);
            this.Controls.Add(this.Destroy_list);
            this.Controls.Add(this.Save_configuration);
            this.Controls.Add(this.Descriptor_Base);
            this.Controls.Add(this.Object_Base);
            this.Controls.Add(this.Runtime);
            this.Controls.Add(this.label9);
            this.Controls.Add(this.Descriptor_Base_Text);
            this.Controls.Add(this.Object_Base_Text);
            this.Controls.Add(this.Character_Coordinates);
            this.Controls.Add(this.Character_Info_2);
            this.Controls.Add(this.Character_Info_1);
            this.Controls.Add(this.label3);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.Start_button);
            this.Controls.Add(this.label1);
            this.Controls.Add(this.Selecting_process);
            this.Font = new System.Drawing.Font("微软雅黑", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.Margin = new System.Windows.Forms.Padding(4);
            this.MaximizeBox = false;
            this.Name = "Main";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Auto Fishing    by Shirley.";
            this.Load += new System.EventHandler(this.Main_Load);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.ComboBox Selecting_process;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Button Start_button;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.Label Character_Info_1;
        private System.Windows.Forms.Label Character_Info_2;
        private System.Windows.Forms.Label Character_Coordinates;
        private System.Windows.Forms.Label Object_Base_Text;
        private System.Windows.Forms.Label Descriptor_Base_Text;
        private System.Windows.Forms.Label label9;
        private System.Windows.Forms.Label Runtime;
        private System.Windows.Forms.Label Object_Base;
        private System.Windows.Forms.Label Descriptor_Base;
        private System.Windows.Forms.Button Save_configuration;
        private System.Windows.Forms.TextBox Destroy_list;
        private System.Windows.Forms.Label ScriptStatus_Label;
        private System.Windows.Forms.TextBox system_logs;
        private System.Windows.Forms.CheckBox Top_window;
        private System.Windows.Forms.Label label4;
    }
}

