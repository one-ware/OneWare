library ieee; use ieee.std_logic_1164.all; use ieee.numeric_std.all;
entity sub is generic (W : integer := 4); port (clk : in std_logic; d : in std_logic_vector(W-1 downto 0); q : out std_logic_vector(W-1 downto 0)); end;
architecture rtl of sub is signal r : unsigned(W-1 downto 0) := (others => '0'); begin
 process(clk) begin if rising_edge(clk) then r <= unsigned(d); end if; end process; q <= std_logic_vector(r); end;
library ieee; use ieee.std_logic_1164.all; use ieee.numeric_std.all;
entity types_tb is end;
architecture sim of types_tb is
 type state_t is (IDLE, RUN, DONE);
 type rec_t is record valid : std_logic; data : std_logic_vector(6 downto 0); cnt : integer; end record;
 type mem_t is array (0 to 2) of std_logic_vector(3 downto 0);
 type recs_t is array (1 downto 0) of rec_t;
 type urec_t is record a : std_logic_vector; b : bit; end record;
 type uarr_t is array (natural range <>) of std_logic_vector;
 signal clk : std_logic := '0'; signal state : state_t := IDLE; signal rec : rec_t := ('0', (others => '0'), -5);
 signal mem : mem_t := (others => "0000"); signal recs : recs_t; signal b : bit := '0'; signal bv : bit_vector(0 to 4) := "00000";
 signal ok : boolean := false; signal re : real := 0.0; signal t : time := 0 ns; signal i : integer := -1; signal n : natural range 0 to 15 := 0;
 signal ch : character := 'a'; signal sg : signed(8 downto 0) := (others => '0'); signal nine : std_logic_vector(8 downto 0) := "UX01ZWLH-";
 signal ur : urec_t(a(2 downto 0)); signal ua : uarr_t(0 to 1)(4 downto 0);
 signal q0 : std_logic_vector(3 downto 0);
begin
 g : for k in 0 to 1 generate u : entity work.sub generic map (W => 4) port map (clk => clk, d => mem(k), q => open); end generate;
 u0 : entity work.sub port map (clk => clk, d => mem(2), q => q0);
 process begin
  for k in 1 to 40 loop
   clk <= not clk; wait for 5 ns;
   state <= state_t'val(k mod 3); rec.valid <= not rec.valid; rec.data <= std_logic_vector(to_unsigned(k*3 mod 128, 7)); rec.cnt <= -k*1000;
   mem(k mod 3) <= std_logic_vector(to_unsigned(k mod 16, 4)); recs(k mod 2).cnt <= k; recs(0).data <= (others => 'Z'); recs(1).valid <= 'H';
   b <= not b; bv <= bv(1 to 4) & (not bv(0)); ok <= not ok; re <= real(k) * (-1.5); t <= k * 1 us; i <= integer'high - k; n <= k mod 16;
   ch <= character'val(65 + k mod 26); sg <= to_signed(-k, 9); nine <= nine(0) & nine(8 downto 1); ur.a <= "1X0"; ur.b <= '1'; ua(k mod 2) <= std_logic_vector(to_unsigned(k mod 32, 5));
  end loop; wait; end process;
end;
