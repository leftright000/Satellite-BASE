"""A small local authoring UI. Existing SDK projects can receive more cards."""
from pathlib import Path
import tkinter as tk
from tkinter import ttk, filedialog, messagebox
import subprocess
import sys
import st_sdk as sdk

class Creator:
    def __init__(self,window):
        self.w=window
        window.title('Satellite BASE  /  Content Studio')
        window.geometry('1070x755')
        window.minsize(890,675)
        style=ttk.Style(window)
        style.theme_use('clam')
        bg='#111821';fg='#e8f1fa';field='#202e3d';mint='#71dcc5'
        window.configure(bg=bg)
        style.configure('.',background=bg,foreground=fg,font=('Segoe UI',10))
        style.configure('TEntry',fieldbackground=field,insertcolor=fg,bordercolor='#34465a',padding=6)
        style.configure('TCombobox',fieldbackground=field,background=field,arrowcolor=mint,padding=6)
        style.map('TCombobox',fieldbackground=[('readonly',field)],foreground=[('readonly',fg)])
        window.option_add('*TCombobox*Listbox.background',field)
        window.option_add('*TCombobox*Listbox.foreground',fg)
        style.configure('Treeview',background=field,fieldbackground=field,foreground=fg,rowheight=26,borderwidth=0)
        style.configure('Treeview.Heading',background='#223346',foreground=fg,borderwidth=0)
        style.map('Treeview',background=[('selected','#285870')])
        style.configure('TButton',background='#263749',foreground=fg,borderwidth=0,padding=(11,8))
        style.map('TButton',background=[('active','#38536a'),('disabled','#1a2636')])
        style.configure('Go.TButton',background=mint,foreground=bg,font=('Segoe UI Semibold',10))
        style.map('Go.TButton',background=[('active','#9bf3de')])
        style.configure('Title.TLabel',font=('Segoe UI Semibold',18))
        style.configure('Tag.TLabel',font=('Segoe UI Semibold',10),foreground=mint)
        f=ttk.Frame(window,padding=22);f.pack(fill='both',expand=True)
        f.columnconfigure(0,weight=4);f.columnconfigure(1,weight=6);f.rowconfigure(2,weight=1)
        ttk.Label(f,text='ST BASE    /    CONTENT API 1.0',style='Tag.TLabel').grid(row=0,column=0,sticky='w')
        ttk.Label(f,text='Create an expansion',style='Title.TLabel').grid(row=1,column=0,sticky='w',pady=(4,16))
        self.info=tk.StringVar()
        ttk.Label(f,textvariable=self.info,style='Tag.TLabel').grid(row=1,column=1,sticky='e')
        left=ttk.Frame(f,padding=(0,0,20,0));left.grid(row=2,column=0,sticky='nsew')
        left.columnconfigure(0,weight=1)
        self.fields={}
        for i,k in enumerate(['Project folder','Pack ID','Author','Template','Item ID','Title','Menu category']):
            ttk.Label(left,text=k).grid(row=i*2,column=0,sticky='w',pady=(5,2))
            value=self.fields[k]=tk.StringVar()
            if k=='Template':
                w=ttk.Combobox(left,values=list(sdk.TEMPLATES),textvariable=value,state='readonly')
                w.bind('<<ComboboxSelected>>',self.load)
            else: w=ttk.Entry(left,textvariable=value,width=36)
            w.grid(row=2*i+1,column=0,sticky='ew')
        ttk.Button(left,text='Browse',command=self.browse).grid(row=1,column=1,sticky='e')
        ttk.Label(left,text='Use an empty folder or select an existing SDK pack.\nModels must be compiled from your pack Assets folder.',wraplength=365).grid(row=14,column=0,columnspan=2,sticky='w',pady=12)
        right=ttk.Frame(f);right.grid(row=2,column=1,sticky='nsew')
        right.columnconfigure(0,weight=1);right.rowconfigure(1,weight=1);right.rowconfigure(4,weight=1)
        ttk.Label(right,text='01   Renderer hierarchy',style='Tag.TLabel').grid(row=0,column=0,sticky='w',pady=(0,6))
        self.mesh=self.table(right,1,'Object','Model')
        row=ttk.Frame(right); row.grid(row=2,column=0,sticky='ew',pady=6)
        ttk.Button(row,text='Assign .vmdl',command=self.assign).pack(side='left')
        ttk.Button(row,text='Reset part',command=self.reset).pack(side='left',padx=6)
        self.mesh.bind('<Double-1>', self.assign)
        ttk.Label(right,text='02   Controller properties',style='Tag.TLabel').grid(row=3,column=0,sticky='w',pady=6)
        self.settings=self.table(right,4,'Property','Value')
        self.settings.bind('<<TreeviewSelect>>',self.select)
        r=ttk.Frame(right);r.grid(row=5,column=0,sticky='ew',pady=6)
        self.val=ttk.Entry(r);self.val.pack(side='left',fill='x',expand=True);self.val.bind('<Return>',self.apply)
        ttk.Button(r,text='Set value',command=self.apply).pack(side='left',padx=4)
        self.notice=tk.StringVar(value='Select a renderer to replace, or keep linked assets for a working prototype.')
        ttk.Label(f,textvariable=self.notice,wraplength=830).grid(row=3,column=0,columnspan=2,sticky='w',pady=10)
        bar=ttk.Frame(f);bar.grid(row=4,column=0,columnspan=2,sticky='ew')
        ttk.Button(bar,text='Validate pack',command=self.check).pack(side='left')
        if (sdk.HERE/'preview.py').is_file():
            ttk.Button(bar,text='Preview in Play',command=self.preview).pack(side='left',padx=8)
        ttk.Button(bar,text='Create item',style='Go.TButton',command=self.create).pack(side='right')
        self.fields['Template'].set('helicopter');self.load()

    def table(self,parent,row,a,b):
        fr=ttk.Frame(parent);fr.grid(row=row,column=0,sticky='nsew')
        view=ttk.Treeview(fr,columns=('name','value'),show='headings',selectmode='browse',height=5)
        for k,t in [('name',a),('value',b)]:
            view.heading(k,text=t,anchor='w');view.column(k,width=195,stretch=True)
        bar=ttk.Scrollbar(fr,orient='vertical',command=view.yview);bar.pack(side='right',fill='y')
        view.configure(yscrollcommand=bar.set);view.pack(fill='both',expand=True)
        return view

    def browse(self):
        path=filedialog.askdirectory(mustexist=False)
        if not path:return
        self.fields['Project folder'].set(path)
        projects=list(Path(path).glob('*.sbproj'))
        if len(projects)==1:
            pack=projects[0].stem
            meta=Path(path)/'Assets/data/st_base'/(pack+'.json')
            if meta.is_file():
                self.fields['Pack ID'].set(pack);self.fields['Author'].set(sdk.read(meta).get('Author',''))
        elif not self.fields['Pack ID'].get(): self.fields['Pack ID'].set(Path(path).name.lower())

    def load(self,*args):
        key=self.fields['Template'].get()
        card,self.data=sdk.template(key)
        self.fields['Menu category'].set(card['Category'])
        self.fields['Item ID'].set(key.replace('-','_'))
        self.fields['Title'].set(key.replace('-',' ').title())
        self.mesh.delete(*self.mesh.get_children());self.settings.delete(*self.settings.get_children())
        self.slots=list(sdk.models(self.data));self.swaps={};self.options={}
        for i,(name,c) in enumerate(self.slots):
            self.mesh.insert('','end',iid=str(i),values=(name.split('/')[-1],Path(c['Model']).name))
        for k,c in sdk.editable(self.data):
            self.settings.insert('','end',iid=k,values=(k,c[k] if c.get(k) not in (None,'') else 'Profile default'))
        self.val.delete(0,'end')
        self.info.set(f'{len(self.slots)} renderers    /    Source    {sdk.TEMPLATES[key][0]}')
        self.mesh.bind('<<TreeviewSelect>>',self.describe)

    def describe(self,*args):
        if self.mesh.selection():
            i=int(self.mesh.selection()[0]);name,c=self.slots[i]
            self.notice.set(f"{name}   /   {self.swaps.get(i,c['Model'])}")

    def assign(self,*args):
        if not self.mesh.selection():return
        i=int(self.mesh.selection()[0])
        try:
            a=self.folder()/'Assets'
            f=filedialog.askopenfilename(initialdir=a,filetypes=[('ModelDoc','*.vmdl')])
            if not f:return
            rel=Path(f).resolve().relative_to(a.resolve()).as_posix()
            self.swaps[i]=rel;self.mesh.set(str(i),'value',Path(f).name+'  *');self.describe()
        except ValueError: messagebox.showerror('Model location','Select your project folder and use a .vmdl inside its Assets directory.')

    def reset(self):
        if self.mesh.selection():
            i=int(self.mesh.selection()[0]);self.swaps.pop(i,None)
            self.mesh.set(str(i),'value',Path(self.slots[i][1]['Model']).name);self.describe()

    def select(self,*args):
        if self.settings.selection():
            k=self.settings.selection()[0];self.val.delete(0,'end')
            v=self.settings.set(k,'value')
            if v!='Profile default': self.val.insert(0,v)
            self.notice.set(k+'    /    '+str(sdk.LIMITS.get(k,'Leave blank to restore the template')))

    def apply(self,*args):
        if not self.settings.selection():return
        k=self.settings.selection()[0];v=self.val.get().strip()
        try:
            if v:self.options[k]=sdk.value(k,v)
            else:self.options.pop(k,None)
            previous=dict(sdk.editable(self.data))[k].get(k)
            self.settings.set(k,'value',self.options.get(k,previous if previous not in (None,'') else 'Profile default'))
        except ValueError as e:messagebox.showerror('Invalid value',str(e))

    def folder(self):
        f=self.fields['Project folder'].get().strip()
        if not f:raise ValueError('Choose a project folder first')
        return Path(f).resolve()

    def create(self):
        try:
            d={k:v.get().strip() for k,v in self.fields.items()}
            path=sdk.create(self.folder(),d['Template'],d['Pack ID'],d['Title'],d['Author'],self.options,self.swaps,d['Menu category'],d['Item ID'])
            self.notice.set(f'Created {path}');self.check()
        except Exception as e:messagebox.showerror('Could not create item',str(e))

    def check(self):
        try:
            r=sdk.audit([self.folder()])
            issues=r['errors']+r['warnings']
            self.notice.set(f"{r['cards']} cards    /    {len(r['errors'])} errors    /    {len(r['warnings'])} warnings")
            if issues:messagebox.showwarning('Pack report','\n'.join(issues[:10]))
            return not r['errors']
        except Exception as e:messagebox.showerror('Validation',str(e));return False

    def preview(self):
        if not self.check(): return
        try:
            self.notice.set('Connecting to Satellite BASE Play...');self.w.update_idletasks()
            if not (sdk.HERE/'preview.py').is_file():
                messagebox.showinfo('Preview','Open your generated .sbproj in the s&box editor with Satellite BASE mounted. Start Sandbox Play and press Q.')
                return
            cmd=[sys.executable,str(sdk.HERE/'preview.py'),str(self.folder())]
            r=subprocess.run(cmd,capture_output=True,text=True,timeout=140,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
            if r.returncode:raise ValueError((r.stderr or r.stdout)[-700:])
            self.notice.set(r.stdout.strip()[-320:])
        except Exception as e:messagebox.showerror('Editor preview',str(e))

def launch():
    w=tk.Tk();Creator(w);w.mainloop()
if __name__=='__main__':launch()

