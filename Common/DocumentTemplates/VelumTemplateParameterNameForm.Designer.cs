namespace Velum.UI.DocumentTemplates
{
  partial class VelumTemplateParameterNameForm
  {
    /// <summary>
    /// Required designer variable.
    /// </summary>
    private System.ComponentModel.IContainer components = null;

    /// <summary>
    /// Clean up any resources being used.
    /// </summary>
    /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
    protected override void Dispose(bool disposing)
    {
      if (disposing && (components != null))
      {
        components.Dispose();
      }
      base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    /// <summary>
    /// Required method for Designer support - do not modify
    /// the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent()
    {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(VelumTemplateParameterNameForm));
            this._rootLayout = new System.Windows.Forms.TableLayoutPanel();
            this._lblParameter = new System.Windows.Forms.Label();
            this._codesRow = new System.Windows.Forms.TableLayoutPanel();
            this._codeColumn1 = new System.Windows.Forms.TableLayoutPanel();
            this._lblCode1 = new System.Windows.Forms.Label();
            this._cmbCode1 = new System.Windows.Forms.ComboBox();
            this._codeColumn2 = new System.Windows.Forms.TableLayoutPanel();
            this._lblCode2 = new System.Windows.Forms.Label();
            this._cmbCode2 = new System.Windows.Forms.ComboBox();
            this._codeColumn3 = new System.Windows.Forms.TableLayoutPanel();
            this._lblCode3 = new System.Windows.Forms.Label();
            this._cmbCode3 = new System.Windows.Forms.ComboBox();
            this._codeColumn4 = new System.Windows.Forms.TableLayoutPanel();
            this._lblCode4 = new System.Windows.Forms.Label();
            this._cmbIndex = new System.Windows.Forms.ComboBox();
            this._resultRow = new System.Windows.Forms.TableLayoutPanel();
            this._lblName = new System.Windows.Forms.Label();
            this._txtName = new System.Windows.Forms.TextBox();
            this._lblDescription = new System.Windows.Forms.Label();
            this._txtDescription = new System.Windows.Forms.TextBox();
            this._lblHint = new System.Windows.Forms.Label();
            this._buttonsRow = new System.Windows.Forms.FlowLayoutPanel();
            this._btnCancel = new System.Windows.Forms.Button();
            this._btnApply = new System.Windows.Forms.Button();
            this._rootLayout.SuspendLayout();
            this._codesRow.SuspendLayout();
            this._codeColumn1.SuspendLayout();
            this._codeColumn2.SuspendLayout();
            this._codeColumn3.SuspendLayout();
            this._codeColumn4.SuspendLayout();
            this._resultRow.SuspendLayout();
            this._buttonsRow.SuspendLayout();
            this.SuspendLayout();
            // 
            // _rootLayout
            // 
            this._rootLayout.ColumnCount = 1;
            this._rootLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._rootLayout.Controls.Add(this._lblParameter, 0, 0);
            this._rootLayout.Controls.Add(this._codesRow, 0, 1);
            this._rootLayout.Controls.Add(this._resultRow, 0, 2);
            this._rootLayout.Controls.Add(this._lblHint, 0, 3);
            this._rootLayout.Controls.Add(this._buttonsRow, 0, 4);
            this._rootLayout.Dock = System.Windows.Forms.DockStyle.Fill;
            this._rootLayout.Location = new System.Drawing.Point(0, 0);
            this._rootLayout.Name = "_rootLayout";
            this._rootLayout.Padding = new System.Windows.Forms.Padding(12);
            this._rootLayout.RowCount = 5;
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._rootLayout.Size = new System.Drawing.Size(536, 232);
            this._rootLayout.TabIndex = 0;
            // 
            // _lblParameter
            // 
            this._lblParameter.AutoSize = true;
            this._lblParameter.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblParameter.Location = new System.Drawing.Point(15, 12);
            this._lblParameter.Margin = new System.Windows.Forms.Padding(3, 0, 3, 6);
            this._lblParameter.Name = "_lblParameter";
            this._lblParameter.Size = new System.Drawing.Size(506, 13);
            this._lblParameter.TabIndex = 0;
            this._lblParameter.Text = "Параметр:";
            // 
            // _codesRow
            // 
            this._codesRow.ColumnCount = 4;
            this._codesRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this._codesRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this._codesRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this._codesRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this._codesRow.Controls.Add(this._codeColumn1, 0, 0);
            this._codesRow.Controls.Add(this._codeColumn2, 1, 0);
            this._codesRow.Controls.Add(this._codeColumn3, 2, 0);
            this._codesRow.Controls.Add(this._codeColumn4, 3, 0);
            this._codesRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._codesRow.Location = new System.Drawing.Point(15, 31);
            this._codesRow.Margin = new System.Windows.Forms.Padding(3, 0, 3, 8);
            this._codesRow.Name = "_codesRow";
            this._codesRow.RowCount = 1;
            this._codesRow.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codesRow.Size = new System.Drawing.Size(506, 52);
            this._codesRow.TabIndex = 1;
            // 
            // _codeColumn1
            // 
            this._codeColumn1.ColumnCount = 1;
            this._codeColumn1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn1.Controls.Add(this._lblCode1, 0, 0);
            this._codeColumn1.Controls.Add(this._cmbCode1, 0, 1);
            this._codeColumn1.Dock = System.Windows.Forms.DockStyle.Fill;
            this._codeColumn1.Location = new System.Drawing.Point(0, 0);
            this._codeColumn1.Margin = new System.Windows.Forms.Padding(0);
            this._codeColumn1.Name = "_codeColumn1";
            this._codeColumn1.RowCount = 2;
            this._codeColumn1.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._codeColumn1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn1.Size = new System.Drawing.Size(126, 52);
            this._codeColumn1.TabIndex = 0;
            // 
            // _lblCode1
            // 
            this._lblCode1.AutoSize = true;
            this._lblCode1.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblCode1.Location = new System.Drawing.Point(3, 0);
            this._lblCode1.Margin = new System.Windows.Forms.Padding(3, 0, 3, 3);
            this._lblCode1.Name = "_lblCode1";
            this._lblCode1.Size = new System.Drawing.Size(120, 13);
            this._lblCode1.TabIndex = 0;
            this._lblCode1.Text = "Тип";
            // 
            // _cmbCode1
            // 
            this._cmbCode1.Dock = System.Windows.Forms.DockStyle.Fill;
            this._cmbCode1.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._cmbCode1.FormattingEnabled = true;
            this._cmbCode1.Location = new System.Drawing.Point(3, 19);
            this._cmbCode1.Name = "_cmbCode1";
            this._cmbCode1.Size = new System.Drawing.Size(120, 21);
            this._cmbCode1.TabIndex = 1;
            // 
            // _codeColumn2
            // 
            this._codeColumn2.ColumnCount = 1;
            this._codeColumn2.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn2.Controls.Add(this._lblCode2, 0, 0);
            this._codeColumn2.Controls.Add(this._cmbCode2, 0, 1);
            this._codeColumn2.Dock = System.Windows.Forms.DockStyle.Fill;
            this._codeColumn2.Location = new System.Drawing.Point(126, 0);
            this._codeColumn2.Margin = new System.Windows.Forms.Padding(0);
            this._codeColumn2.Name = "_codeColumn2";
            this._codeColumn2.RowCount = 2;
            this._codeColumn2.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._codeColumn2.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn2.Size = new System.Drawing.Size(126, 52);
            this._codeColumn2.TabIndex = 1;
            // 
            // _lblCode2
            // 
            this._lblCode2.AutoSize = true;
            this._lblCode2.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblCode2.Location = new System.Drawing.Point(3, 0);
            this._lblCode2.Margin = new System.Windows.Forms.Padding(3, 0, 3, 3);
            this._lblCode2.Name = "_lblCode2";
            this._lblCode2.Size = new System.Drawing.Size(120, 13);
            this._lblCode2.TabIndex = 0;
            this._lblCode2.Text = "Сущность";
            // 
            // _cmbCode2
            // 
            this._cmbCode2.Dock = System.Windows.Forms.DockStyle.Fill;
            this._cmbCode2.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._cmbCode2.FormattingEnabled = true;
            this._cmbCode2.Location = new System.Drawing.Point(3, 19);
            this._cmbCode2.Name = "_cmbCode2";
            this._cmbCode2.Size = new System.Drawing.Size(120, 21);
            this._cmbCode2.TabIndex = 1;
            // 
            // _codeColumn3
            // 
            this._codeColumn3.ColumnCount = 1;
            this._codeColumn3.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn3.Controls.Add(this._lblCode3, 0, 0);
            this._codeColumn3.Controls.Add(this._cmbCode3, 0, 1);
            this._codeColumn3.Dock = System.Windows.Forms.DockStyle.Fill;
            this._codeColumn3.Location = new System.Drawing.Point(252, 0);
            this._codeColumn3.Margin = new System.Windows.Forms.Padding(0);
            this._codeColumn3.Name = "_codeColumn3";
            this._codeColumn3.RowCount = 2;
            this._codeColumn3.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._codeColumn3.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn3.Size = new System.Drawing.Size(126, 52);
            this._codeColumn3.TabIndex = 2;
            // 
            // _lblCode3
            // 
            this._lblCode3.AutoSize = true;
            this._lblCode3.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblCode3.Location = new System.Drawing.Point(3, 0);
            this._lblCode3.Margin = new System.Windows.Forms.Padding(3, 0, 3, 3);
            this._lblCode3.Name = "_lblCode3";
            this._lblCode3.Size = new System.Drawing.Size(120, 13);
            this._lblCode3.TabIndex = 0;
            this._lblCode3.Text = "Уточнитель";
            // 
            // _cmbCode3
            // 
            this._cmbCode3.Dock = System.Windows.Forms.DockStyle.Fill;
            this._cmbCode3.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._cmbCode3.FormattingEnabled = true;
            this._cmbCode3.Location = new System.Drawing.Point(3, 19);
            this._cmbCode3.Name = "_cmbCode3";
            this._cmbCode3.Size = new System.Drawing.Size(120, 21);
            this._cmbCode3.TabIndex = 1;
            // 
            // _codeColumn4
            // 
            this._codeColumn4.ColumnCount = 1;
            this._codeColumn4.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn4.Controls.Add(this._lblCode4, 0, 0);
            this._codeColumn4.Controls.Add(this._cmbIndex, 0, 1);
            this._codeColumn4.Dock = System.Windows.Forms.DockStyle.Fill;
            this._codeColumn4.Location = new System.Drawing.Point(378, 0);
            this._codeColumn4.Margin = new System.Windows.Forms.Padding(0);
            this._codeColumn4.Name = "_codeColumn4";
            this._codeColumn4.RowCount = 2;
            this._codeColumn4.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._codeColumn4.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._codeColumn4.Size = new System.Drawing.Size(128, 52);
            this._codeColumn4.TabIndex = 3;
            // 
            // _lblCode4
            // 
            this._lblCode4.AutoSize = true;
            this._lblCode4.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblCode4.Location = new System.Drawing.Point(3, 0);
            this._lblCode4.Margin = new System.Windows.Forms.Padding(3, 0, 3, 3);
            this._lblCode4.Name = "_lblCode4";
            this._lblCode4.Size = new System.Drawing.Size(122, 13);
            this._lblCode4.TabIndex = 0;
            this._lblCode4.Text = "Индекс";
            // 
            // _cmbIndex
            // 
            this._cmbIndex.Dock = System.Windows.Forms.DockStyle.Fill;
            this._cmbIndex.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._cmbIndex.Enabled = false;
            this._cmbIndex.FormattingEnabled = true;
            this._cmbIndex.Location = new System.Drawing.Point(3, 19);
            this._cmbIndex.Name = "_cmbIndex";
            this._cmbIndex.Size = new System.Drawing.Size(122, 21);
            this._cmbIndex.TabIndex = 1;
            // 
            // _resultRow
            // 
            this._resultRow.ColumnCount = 1;
            this._resultRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._resultRow.Controls.Add(this._lblName, 0, 0);
            this._resultRow.Controls.Add(this._txtName, 0, 1);
            this._resultRow.Controls.Add(this._lblDescription, 0, 2);
            this._resultRow.Controls.Add(this._txtDescription, 0, 3);
            this._resultRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._resultRow.Location = new System.Drawing.Point(15, 91);
            this._resultRow.Margin = new System.Windows.Forms.Padding(3, 0, 3, 6);
            this._resultRow.Name = "_resultRow";
            this._resultRow.RowCount = 4;
            this._resultRow.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._resultRow.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._resultRow.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._resultRow.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._resultRow.Size = new System.Drawing.Size(506, 74);
            this._resultRow.TabIndex = 2;
            // 
            // _lblName
            // 
            this._lblName.AutoSize = true;
            this._lblName.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblName.Location = new System.Drawing.Point(3, 0);
            this._lblName.Margin = new System.Windows.Forms.Padding(3, 0, 3, 3);
            this._lblName.Name = "_lblName";
            this._lblName.Size = new System.Drawing.Size(500, 13);
            this._lblName.TabIndex = 0;
            this._lblName.Text = "Имя параметра";
            // 
            // _txtName
            // 
            this._txtName.Dock = System.Windows.Forms.DockStyle.Fill;
            this._txtName.Location = new System.Drawing.Point(3, 19);
            this._txtName.Name = "_txtName";
            this._txtName.ReadOnly = true;
            this._txtName.Size = new System.Drawing.Size(500, 20);
            this._txtName.TabIndex = 1;
            // 
            // _lblDescription
            // 
            this._lblDescription.AutoSize = true;
            this._lblDescription.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblDescription.Location = new System.Drawing.Point(3, 48);
            this._lblDescription.Margin = new System.Windows.Forms.Padding(3, 6, 3, 3);
            this._lblDescription.Name = "_lblDescription";
            this._lblDescription.Size = new System.Drawing.Size(500, 13);
            this._lblDescription.TabIndex = 2;
            this._lblDescription.Text = "Описание параметра";
            // 
            // _txtDescription
            // 
            this._txtDescription.Dock = System.Windows.Forms.DockStyle.Fill;
            this._txtDescription.Location = new System.Drawing.Point(3, 67);
            this._txtDescription.Multiline = true;
            this._txtDescription.Name = "_txtDescription";
            this._txtDescription.ReadOnly = true;
            this._txtDescription.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this._txtDescription.Size = new System.Drawing.Size(500, 4);
            this._txtDescription.TabIndex = 3;
            // 
            // _lblHint
            // 
            this._lblHint.AutoSize = true;
            this._lblHint.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblHint.ForeColor = System.Drawing.SystemColors.GrayText;
            this._lblHint.Location = new System.Drawing.Point(15, 171);
            this._lblHint.Margin = new System.Windows.Forms.Padding(3, 0, 3, 6);
            this._lblHint.Name = "_lblHint";
            this._lblHint.Size = new System.Drawing.Size(506, 13);
            this._lblHint.TabIndex = 3;
            this._lblHint.Text = "Значение можно не выбирать ни в одном списке, ни в одном, ни в двух, ни в трёх.";
            // 
            // _buttonsRow
            // 
            this._buttonsRow.Controls.Add(this._btnCancel);
            this._buttonsRow.Controls.Add(this._btnApply);
            this._buttonsRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._buttonsRow.FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft;
            this._buttonsRow.Location = new System.Drawing.Point(15, 190);
            this._buttonsRow.Margin = new System.Windows.Forms.Padding(3, 0, 3, 0);
            this._buttonsRow.Name = "_buttonsRow";
            this._buttonsRow.Size = new System.Drawing.Size(506, 30);
            this._buttonsRow.TabIndex = 4;
            // 
            // _btnCancel
            // 
            this._btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this._btnCancel.Location = new System.Drawing.Point(411, 0);
            this._btnCancel.Margin = new System.Windows.Forms.Padding(3, 0, 0, 0);
            this._btnCancel.Name = "_btnCancel";
            this._btnCancel.Size = new System.Drawing.Size(95, 28);
            this._btnCancel.TabIndex = 1;
            this._btnCancel.Text = "Отмена";
            this._btnCancel.UseVisualStyleBackColor = true;
            // 
            // _btnApply
            // 
            this._btnApply.Location = new System.Drawing.Point(313, 0);
            this._btnApply.Margin = new System.Windows.Forms.Padding(3, 0, 0, 0);
            this._btnApply.Name = "_btnApply";
            this._btnApply.Size = new System.Drawing.Size(95, 28);
            this._btnApply.TabIndex = 0;
            this._btnApply.Text = "Применить";
            this._btnApply.UseVisualStyleBackColor = true;
            // 
            // VelumTemplateParameterNameForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this._btnCancel;
            this.ClientSize = new System.Drawing.Size(536, 232);
            this.Controls.Add(this._rootLayout);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "VelumTemplateParameterNameForm";
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Имя параметра шаблона";
            this._rootLayout.ResumeLayout(false);
            this._rootLayout.PerformLayout();
            this._codesRow.ResumeLayout(false);
            this._codeColumn1.ResumeLayout(false);
            this._codeColumn1.PerformLayout();
            this._codeColumn2.ResumeLayout(false);
            this._codeColumn2.PerformLayout();
            this._codeColumn3.ResumeLayout(false);
            this._codeColumn3.PerformLayout();
            this._codeColumn4.ResumeLayout(false);
            this._codeColumn4.PerformLayout();
            this._resultRow.ResumeLayout(false);
            this._resultRow.PerformLayout();
            this._buttonsRow.ResumeLayout(false);
            this.ResumeLayout(false);

    }

    #endregion

    private System.Windows.Forms.TableLayoutPanel _rootLayout;
    private System.Windows.Forms.Label _lblParameter;
    private System.Windows.Forms.TableLayoutPanel _codesRow;
    private System.Windows.Forms.TableLayoutPanel _codeColumn1;
    private System.Windows.Forms.Label _lblCode1;
    private System.Windows.Forms.ComboBox _cmbCode1;
    private System.Windows.Forms.TableLayoutPanel _codeColumn2;
    private System.Windows.Forms.Label _lblCode2;
    private System.Windows.Forms.ComboBox _cmbCode2;
    private System.Windows.Forms.TableLayoutPanel _codeColumn3;
    private System.Windows.Forms.Label _lblCode3;
    private System.Windows.Forms.ComboBox _cmbCode3;
    private System.Windows.Forms.TableLayoutPanel _codeColumn4;
    private System.Windows.Forms.Label _lblCode4;
    private System.Windows.Forms.ComboBox _cmbIndex;
    private System.Windows.Forms.TableLayoutPanel _resultRow;
    private System.Windows.Forms.Label _lblName;
    private System.Windows.Forms.TextBox _txtName;
    private System.Windows.Forms.Label _lblDescription;
    private System.Windows.Forms.TextBox _txtDescription;
    private System.Windows.Forms.Label _lblHint;
    private System.Windows.Forms.FlowLayoutPanel _buttonsRow;
    private System.Windows.Forms.Button _btnCancel;
    private System.Windows.Forms.Button _btnApply;
  }
}